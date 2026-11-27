using System;
using System.Collections.Generic;

namespace RobaColores.Game.Core
{
    public enum GamePhase
    {
        Setup,
        AwaitingOrderRoll,
        AwaitingMoveRoll,
        AwaitingPathChoice,
        MinigameRunning,
        AwaitingRowSelection,
        GameOver,
    }

    public enum GameEventType
    {
        OrderRollStarted, OrderRollCompleted, OrderDetermined, TurnStarted, TurnSkipped, MoveRolled, TimePenaltyApplied, PathChoiceRequired, PlayerMoved,
        MinigameStarted, MinigameFinished, EmptyMinigamePenalty, RowSelectionRequired, RewardsApplied, NoWinnerInMinigame, PlayerDisqualified, GameOver,
    }

    public sealed class GameEvent
    {
        public GameEventType Type;
        public int PlayerId = -1;
        public int A;
        public int B;
        public string Text;
        public override string ToString() { return Type + " p=" + PlayerId + " a=" + A + " b=" + B + (Text != null ? " " + Text : ""); }
    }

    // Orquesta una partida completa. Es C# puro: no depende de Unity, de escenas ni de la red.
    // La capa de presentacion llama a estos metodos y escucha Event. Cada metodo valida la fase actual.
    public sealed class GameSession
    {
        public GameConfig Config { get; private set; }
        public BoardGraph Board { get; private set; }
        public FigureCatalog Catalog { get; private set; }
        readonly IRandom rng;
        readonly InitialDie initialDie = new InitialDie();
        readonly MoveDie moveDie;

        readonly List<PlayerState> players = new List<PlayerState>();
        readonly Dictionary<int, PlayerState> playersById = new Dictionary<int, PlayerState>();
        readonly List<GameEvent> log = new List<GameEvent>();
        List<int> turnOrder = new List<int>();
        readonly Stack<List<int>> pendingOrderGroups = new Stack<List<int>>();
        List<int> activeOrderGroup;
        int orderRollIndex;
        int currentIndex;
        int pendingSteps;
        int rollOriginTileId = -1;          // casilla desde la que se tiró el dado que originó el reto
        int minigameTriggerPlayerId = -1;   // quien tiró ese dado
        int minigameReturnTileId = -1;      // casilla a la que retrocede si entrega en blanco
        List<int> winnersOfRound = new List<int>();
        Dictionary<int, EvaluationResult> lastEvaluation;
        ChallengeDeck challengeDeck;

        public event Action<GameEvent> Event;

        public GameMode Mode { get { return Config.Mode; } }
        public GamePhase Phase { get; private set; }
        public int? CurrentOrderPlayerId { get; private set; }
        public IList<PlayerState> Players { get { return players; } }
        public IList<int> TurnOrder { get { return turnOrder; } }
        public TurnOrderResult OrderResult { get; private set; }
        public IList<GameEvent> Log { get { return log; } }
        public MinigameRound Round { get; private set; }
        public Dictionary<int, EvaluationResult> LastEvaluation { get { return lastEvaluation; } }
        public IList<int> RoundWinners { get { return winnersOfRound; } }
        public IList<int> PathOptions { get; private set; }
        public MoveFace LastMoveFace { get; private set; }
        public GameOutcome Outcome { get; private set; }
        public bool Aborted { get; private set; }
        public PlayerState CurrentPlayer { get { return players.Count == 0 || turnOrder.Count == 0 ? null : playersById[turnOrder[currentIndex]]; } }

        public GameSession(GameConfig config, BoardGraph board, FigureCatalog catalog, IRandom random)
        {
            Config = config; Board = board; Catalog = catalog; rng = random;
            moveDie = new MoveDie(config.MoveDieFaces);
            Outcome = GameOutcome.Continue;
            PathOptions = new List<int>();
            Phase = GamePhase.Setup;
        }

        public PlayerState GetPlayer(int id) { return playersById[id]; }

        // ---------------- Preparacion ----------------

        // Cada jugador conserva su personaje toda la partida; no se pueden repetir personajes.
        public PlayerState AddPlayer(string name, int characterId)
        {
            Require(Phase == GamePhase.Setup, "Solo se pueden anadir jugadores antes de empezar.");
            if (players.Count >= Config.MaxPlayers) throw new InvalidOperationException("Maximo de jugadores alcanzado.");
            if (!Config.AllowRepeatedCharacters)
                foreach (var p in players) if (p.CharacterId == characterId) throw new InvalidOperationException("Personaje ya elegido.");
            var player = new PlayerState
            {
                Id = players.Count,
                Name = name,
                CharacterId = characterId,
                Inventory = new Inventory(Config.PaletteSize, Config.InitialUnitsPerColor),
            };
            players.Add(player);
            playersById[player.Id] = player;
            return player;
        }

        // Solo en la sala de espera: al irse un jugador se reenumera a los demás para que su
        // id siga siendo su posición (el servidor de móviles usa el mismo criterio).
        public bool RemovePlayer(int id)
        {
            if (Phase != GamePhase.Setup || id < 0 || id >= players.Count) return false;
            players.RemoveAt(id);
            playersById.Clear();
            for (int i = 0; i < players.Count; i++)
            {
                players[i].Id = i;
                playersById[i] = players[i];
            }
            return true;
        }

        public void StartGame()
        {
            Require(Phase == GamePhase.Setup, "La partida ya empezo.");
            if (players.Count < Config.MinPlayers) throw new InvalidOperationException("Faltan jugadores.");
            int maxPlayers = Mode == GameMode.Simultaneous
                ? Math.Min(Config.MaxPlayers, Config.MaxSimultaneousPlayers)
                : Config.MaxPlayers;
            if (players.Count > maxPlayers)
                throw new InvalidOperationException("El modo simultaneo admite como maximo " + maxPlayers + " jugadores.");
            var problems = Board.Validate();
            if (problems.Count > 0) throw new InvalidOperationException("Tablero invalido: " + string.Join("; ", problems.ToArray()));
            if (Catalog.All.Count == 0) throw new InvalidOperationException("El catalogo de figuras esta vacio.");
            foreach (var f in Catalog.All) f.Validate(Config.PaletteSize);

            foreach (var p in players) p.TileId = Board.StartId;
            // En simultaneo todos comparten figura: barajar barajas consumiria azar del dado sin necesidad.
            if (Mode == GameMode.TurnBased) challengeDeck = new ChallengeDeck(Catalog, players, rng);

            OrderResult = new TurnOrderResult();
            turnOrder = OrderResult.Order;
            currentIndex = 0;
            var ids = new List<int>();
            foreach (var p in players) ids.Add(p.Id);

            if (Mode == GameMode.Simultaneous)
            {
                // El orden de llegada al QR manda: no hay dado de orden.
                turnOrder = new List<int>(ids);
                OrderResult.Order = new List<int>(ids);
                CurrentOrderPlayerId = null;
                Emit(new GameEvent { Type = GameEventType.OrderDetermined, PlayerId = turnOrder[0], Text = "orden de llegada" });
                Phase = GamePhase.AwaitingMoveRoll;
                BeginTurn();
                return;
            }

            pendingOrderGroups.Push(ids);
            Phase = GamePhase.AwaitingOrderRoll;
            BeginNextOrderGroup();
        }

        // Un jugador del móvil puede abandonar la partida. Se cierra de forma limpia para que
        // nadie quede esperando un turno que ya no va a llegar.
        public void Abort()
        {
            if (Phase == GamePhase.Setup || Phase == GamePhase.GameOver) return;
            Aborted = true;
            Round = null;
            Phase = GamePhase.GameOver;
            Outcome = new GameOutcome { Kind = OutcomeKind.NoWinner, WinnerId = -1 };
            Emit(new GameEvent { Type = GameEventType.GameOver, PlayerId = -1 });
        }

        public int RollOrderDie()
        {
            Require(Phase == GamePhase.AwaitingOrderRoll, "No es momento de tirar el dado de orden.");
            int playerId = CurrentOrderPlayerId.Value;
            int roll = initialDie.Roll(rng);
            OrderResult.Rounds[OrderResult.Rounds.Count - 1][playerId] = roll;
            Emit(new GameEvent { Type = GameEventType.OrderRollCompleted, PlayerId = playerId, A = roll });

            orderRollIndex++;
            if (orderRollIndex < activeOrderGroup.Count)
            {
                CurrentOrderPlayerId = activeOrderGroup[orderRollIndex];
                Emit(new GameEvent { Type = GameEventType.OrderRollStarted, PlayerId = CurrentOrderPlayerId.Value });
            }
            else
            {
                ResolveOrderGroup();
            }

            return roll;
        }

        void ResolveOrderGroup()
        {
            var rolls = OrderResult.Rounds[OrderResult.Rounds.Count - 1];
            var values = new List<int>(rolls.Values);
            values.Sort((a, b) => b.CompareTo(a));
            var segments = new List<List<int>>();
            var seen = new HashSet<int>();
            foreach (var value in values)
            {
                if (!seen.Add(value)) continue;
                var tied = new List<int>();
                foreach (var id in activeOrderGroup)
                    if (rolls[id] == value) tied.Add(id);
                segments.Add(tied);
            }

            for (int i = segments.Count - 1; i >= 0; i--)
                pendingOrderGroups.Push(segments[i]);
            activeOrderGroup = null;
            BeginNextOrderGroup();
        }

        void BeginNextOrderGroup()
        {
            while (pendingOrderGroups.Count > 0)
            {
                var group = pendingOrderGroups.Pop();
                if (group.Count == 1)
                {
                    turnOrder.Add(group[0]);
                    continue;
                }

                activeOrderGroup = group;
                orderRollIndex = 0;
                CurrentOrderPlayerId = group[0];
                OrderResult.Rounds.Add(new Dictionary<int, int>());
                Emit(new GameEvent { Type = GameEventType.OrderRollStarted, PlayerId = CurrentOrderPlayerId.Value });
                return;
            }

            CurrentOrderPlayerId = null;
            Emit(new GameEvent { Type = GameEventType.OrderDetermined, PlayerId = turnOrder[0] });
            BeginTurn();
        }

        // ---------------- Turnos y movimiento ----------------

        void BeginTurn()
        {
            if (CheckEliminationAndMaybeEnd()) return;
            for (int guard = 0; guard < players.Count * 3; guard++)
            {
                var p = CurrentPlayer;
                if (p.Disqualified) { currentIndex = (currentIndex + 1) % turnOrder.Count; continue; }
                if (p.SkipNextTurn)
                {
                    p.SkipNextTurn = false;   // el turno perdido se consume aqui, al empezar su turno
                    Emit(new GameEvent { Type = GameEventType.TurnSkipped, PlayerId = p.Id });
                    currentIndex = (currentIndex + 1) % turnOrder.Count;
                    continue;
                }
                Phase = GamePhase.AwaitingMoveRoll;
                Emit(new GameEvent { Type = GameEventType.TurnStarted, PlayerId = p.Id });
                return;
            }
            throw new InvalidOperationException("No hay jugador disponible para jugar el turno.");
        }

        void EndTurn()
        {
            currentIndex = (currentIndex + 1) % turnOrder.Count;
            BeginTurn();
        }

        public MoveFace RollMoveDie()
        {
            Require(Phase == GamePhase.AwaitingMoveRoll, "No es momento de tirar el dado de movimiento.");
            var p = CurrentPlayer;
            var face = moveDie.Roll(rng);
            LastMoveFace = face;
            Emit(new GameEvent { Type = GameEventType.MoveRolled, PlayerId = p.Id, A = (int)face.Kind, B = face.Steps });
            switch (face.Kind)
            {
                case MoveFaceKind.Advance:
                    rollOriginTileId = p.TileId;
                    pendingSteps = face.Steps;
                    AdvanceSteps();
                    break;
                case MoveFaceKind.LoseTurn:
                    p.SkipNextTurn = true;
                    EndTurn();
                    break;
                case MoveFaceKind.TimePenalty:
                    p.PendingTimePenalty = Config.TimePenaltySeconds;
                    Emit(new GameEvent { Type = GameEventType.TimePenaltyApplied, PlayerId = p.Id, A = (int)Config.TimePenaltySeconds });
                    EndTurn();
                    break;
            }
            return face;
        }

        // Avanza paso a paso hasta agotar los pasos, llegar a la meta o encontrar una bifurcacion.
        void AdvanceSteps()
        {
            var p = CurrentPlayer;
            while (pendingSteps > 0)
            {
                var tile = Board.Get(p.TileId);
                if (tile.IsFinish) break;
                if (tile.Next.Count == 0) { pendingSteps = 0; break; }
                if (tile.Next.Count > 1)
                {
                    PathOptions = new List<int>(tile.Next);
                    Phase = GamePhase.AwaitingPathChoice;
                    Emit(new GameEvent { Type = GameEventType.PathChoiceRequired, PlayerId = p.Id, A = pendingSteps });
                    return;
                }
                MoveTo(p, tile.Next[0]);
                pendingSteps--;
                if (Board.Get(p.TileId).IsFinish) break;
            }
            Landed();
        }

        // El jugador elige uno de los caminos validos de la bifurcacion en la que esta.
        public void ChoosePath(int tileId)
        {
            Require(Phase == GamePhase.AwaitingPathChoice, "No hay una bifurcacion pendiente.");
            if (!PathOptions.Contains(tileId)) throw new InvalidOperationException("Camino no valido desde esta casilla.");
            var p = CurrentPlayer;
            PathOptions = new List<int>();
            MoveTo(p, tileId);
            pendingSteps--;
            Phase = GamePhase.AwaitingMoveRoll;
            if (Board.Get(p.TileId).IsFinish) pendingSteps = 0;
            AdvanceSteps();
        }

        void MoveTo(PlayerState p, int tileId)
        {
            int from = p.TileId;
            p.TileId = tileId;
            Emit(new GameEvent { Type = GameEventType.PlayerMoved, PlayerId = p.Id, A = from, B = tileId });
        }

        void Landed()
        {
            var p = CurrentPlayer;
            var tile = Board.Get(p.TileId);
            if (tile.IsFinish)
            {
                Outcome = new GameOutcome { Kind = OutcomeKind.WinByFinish, WinnerId = p.Id };
                Phase = GamePhase.GameOver;
                Emit(new GameEvent { Type = GameEventType.GameOver, PlayerId = p.Id, A = (int)OutcomeKind.WinByFinish });
                return;
            }
            if (tile.TriggersMinigame) StartMinigame(tile);
            else EndTurn();
        }

        // ---------------- Minijuego ----------------

        void StartMinigame(BoardTile tile)
        {
            var category = Config.CategoryByColor[tile.Color];
            var difficulty = tile.Difficulty;
            var participants = new List<PlayerState>();
            foreach (var p in players) if (p.IsActive) participants.Add(p);

            FigureDefinition reference;
            var ownFigures = new Dictionary<int, FigureDefinition>();

            if (Mode == GameMode.TurnBased)
            {
                // Uno por uno: todos pintan su propia figura (misma categoria y dificultad) y
                // cada uno termina cuando quiere. Se mantiene el robo de filas entre todos.
                reference = challengeDeck.Pick(participants[0].Id, category, difficulty);
                foreach (var p in participants)
                {
                    var own = p.Id == participants[0].Id ? reference : challengeDeck.Pick(p.Id, category, difficulty);
                    ownFigures[p.Id] = own;
                }
            }
            else
            {
                // Simultaneo: todos ven la misma figura en la pantalla grande y pintan en su movil.
                reference = Catalog.Pick(category, difficulty, rng);
                foreach (var p in participants) ownFigures[p.Id] = reference;
            }

            Round = new MinigameRound(reference, category, participants, Config.MinigameSeconds, Config.PaletteSize,
                Mode, ownFigures);
            minigameTriggerPlayerId = CurrentPlayer.Id;
            minigameReturnTileId = rollOriginTileId >= 0 ? rollOriginTileId : CurrentPlayer.TileId;
            if (Mode == GameMode.TurnBased)
            {
                Round.SetTurnOrder(turnOrder);
                Round.ActivatePlayer(CurrentPlayer.Id);
            }
            Phase = GamePhase.MinigameRunning;
            Emit(new GameEvent { Type = GameEventType.MinigameStarted, PlayerId = CurrentPlayer.Id, A = (int)category, Text = reference.Id });
        }

        public void Tick(float deltaSeconds)
        {
            if (Phase != GamePhase.MinigameRunning) return;
            Round.Tick(deltaSeconds);
            if (Round.Finished) OnMinigameFinished();
        }

        public bool PressFinish(int playerId)
        {
            if (Phase != GamePhase.MinigameRunning || !Round.IsParticipant(playerId)) return false;
            bool emptyGrid = Round.IsGridEmpty(playerId);
            // En modo por turnos el reto sigue abierto hasta que todos han terminado.
            bool ok = Round.PressFinish(playerId);
            if (!ok) return false;
            if (emptyGrid) ApplyEmptyGridPenalty(playerId);
            if (Round.Finished) OnMinigameFinished();
            return true;
        }

        // Entregar sin haber pintado cuesta 50 pixeles. Si ademas es quien lanzo el dado,
        // su peon vuelve a la casilla desde la que salio (la casilla anterior al reto).
        void ApplyEmptyGridPenalty(int playerId)
        {
            var p = playersById[playerId];
            int left = 50, takenTotal = 0, mainColor = -1;
            var order = new List<int>();
            for (int c = 0; c < Config.PaletteSize; c++) order.Add(c);
            order.Sort((a, b) => p.Inventory.Get(b).CompareTo(p.Inventory.Get(a)));
            foreach (int c in order)
            {
                if (left <= 0) break;
                int take = Math.Min(left, p.Inventory.Get(c));
                if (take <= 0) continue;
                if (mainColor < 0) mainColor = c;
                p.Inventory.TryTake(c, take);
                left -= take;
                takenTotal += take;
            }
            bool retreats = playerId == minigameTriggerPlayerId && minigameReturnTileId >= 0 &&
                            Board.Get(minigameReturnTileId) != null;
            if (retreats)
            {
                int from = p.TileId;
                p.TileId = minigameReturnTileId;
                Emit(new GameEvent { Type = GameEventType.PlayerMoved, PlayerId = playerId, A = from, B = minigameReturnTileId });
            }
            Emit(new GameEvent { Type = GameEventType.EmptyMinigamePenalty, PlayerId = playerId, A = takenTotal, B = mainColor,
                Text = retreats ? "RETROCEDE" : "" });
        }

        void OnMinigameFinished()
        {
            lastEvaluation = Round.Evaluate(Config.Score);
            Emit(new GameEvent { Type = GameEventType.MinigameFinished, PlayerId = Round.FinishedByPlayerId, A = (int)Round.Reason });

            double best = double.MinValue;
            bool turnBasedWithFinishers = Mode == GameMode.TurnBased;
            // En simultaneo solo cuenta la figura de quien pulso primero TERMINAR.
            bool firstFinisher = Mode == GameMode.Simultaneous && Round.Reason == FinishReason.PlayerPressed &&
                Round.FinishedByPlayerId >= 0 && lastEvaluation.ContainsKey(Round.FinishedByPlayerId);
            foreach (var kv in lastEvaluation)
            {
                if (firstFinisher && kv.Key != Round.FinishedByPlayerId) continue;
                if (turnBasedWithFinishers && !Round.IsPlayerDone(kv.Key)) continue;   // solo quien completo su figura
                if (kv.Value.Score > best) best = kv.Value.Score;
            }
            if (turnBasedWithFinishers && best == double.MinValue)
            {
                // Nadie termino antes del tiempo: se evalua a todos para decide el robo.
                turnBasedWithFinishers = false;
                foreach (var kv in lastEvaluation) if (kv.Value.Score > best) best = kv.Value.Score;
            }
            winnersOfRound = new List<int>();
            if (best >= Config.MinWinningScore)
            {
                if (firstFinisher)
                {
                    // Llega el primero que pulsa TERMINAR: no hay reparto ni desempate posterior.
                    winnersOfRound.Add(Round.FinishedByPlayerId);
                }
                else
                {
                    foreach (var kv in lastEvaluation)
                    {
                        if (turnBasedWithFinishers && !Round.IsPlayerDone(kv.Key)) continue;
                        if (Math.Abs(kv.Value.Score - best) < 1e-9) winnersOfRound.Add(kv.Key);
                    }
                    winnersOfRound.Sort();   // sin desempate por orden de finalizacion
                }
            }

            if (winnersOfRound.Count == 0) Emit(new GameEvent { Type = GameEventType.NoWinnerInMinigame });
            if (winnersOfRound.Count == 0 || RowRobbery.Opponents(winnersOfRound, Round).Count == 0)
            {
                FinishResolution();
                return;
            }
            Phase = GamePhase.AwaitingRowSelection;
            Emit(new GameEvent { Type = GameEventType.RowSelectionRequired, A = winnersOfRound.Count });
        }

        // selecciones: ganador -> (oponente -> fila elegida).
        public List<RobberyTransfer> ResolveRewards(IDictionary<int, IDictionary<int, int>> selections)
        {
            Require(Phase == GamePhase.AwaitingRowSelection, "No hay un robo pendiente.");
            var byId = new Dictionary<int, PlayerState>(playersById);
            var transfers = RowRobbery.Resolve(winnersOfRound, byId, Round, selections, Config.PaletteSize);
            Emit(new GameEvent { Type = GameEventType.RewardsApplied, A = transfers.Count });
            FinishResolution();
            return transfers;
        }

        void FinishResolution()
        {
            var newly = Rules.UpdateDisqualifications(players, Catalog, Config.PaletteSize);
            foreach (var p in newly) Emit(new GameEvent { Type = GameEventType.PlayerDisqualified, PlayerId = p.Id });
            Round = null;
            minigameTriggerPlayerId = -1;
            minigameReturnTileId = -1;
            rollOriginTileId = -1;
            if (CheckEliminationAndMaybeEnd()) return;
            EndTurn();
        }

        bool CheckEliminationAndMaybeEnd()
        {
            if (Phase == GamePhase.Setup || Phase == GamePhase.GameOver) return Phase == GamePhase.GameOver;
            var outcome = VictoryChecker.CheckElimination(players);
            if (outcome.Kind == OutcomeKind.None) return false;
            Outcome = outcome;
            Phase = GamePhase.GameOver;
            Emit(new GameEvent { Type = GameEventType.GameOver, PlayerId = outcome.WinnerId, A = (int)outcome.Kind });
            return true;
        }

        // ---------------- Utilidades ----------------

        void Emit(GameEvent e)
        {
            log.Add(e);
            var handler = Event;
            if (handler != null) handler(e);
        }

        static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }

        // Reparte figuras distintas por jugador dentro de una misma categoria y dificultad.
        // Se crea al empezar la partida, asi el reto de cada jugador es estable durante toda la partida.
        sealed class ChallengeDeck
        {
            readonly FigureCatalog catalog;
            readonly IRandom rng;
            readonly Dictionary<string, List<FigureDefinition>> pools = new Dictionary<string, List<FigureDefinition>>();
            readonly Dictionary<string, int> consumed = new Dictionary<string, int>();

            public ChallengeDeck(FigureCatalog catalog, IEnumerable<PlayerState> players, IRandom rng)
            {
                this.catalog = catalog; this.rng = rng;
                var categories = new[] { Category.PartesDelCuerpo, Category.FrutasYVerduras, Category.AccesoriosDeRopa,
                    Category.Animales, Category.Profesiones, Category.Deportes, Category.Astronomia };
                var difficulties = new[] { Difficulty.Facil, Difficulty.Intermedio, Difficulty.Dificil };
                foreach (var c in categories)
                    foreach (var d in difficulties)
                    {
                        var list = catalog.Find(c, d);
                        if (list.Count == 0) continue;
                        // Baraja una sola vez por reto con el rng de la partida.
                        for (int i = list.Count - 1; i > 0; i--)
                        {
                            int j = rng.Next(0, i + 1);
                            var tmp = list[i]; list[i] = list[j]; list[j] = tmp;
                        }
                        pools[Key(c, d)] = list;
                        consumed[Key(c, d)] = 0;
                    }
            }

            public FigureDefinition Pick(int playerId, Category category, Difficulty difficulty)
            {
                string key = Key(category, difficulty);
                List<FigureDefinition> pool;
                if (pools.TryGetValue(key, out pool) && pool.Count > 0)
                {
                    int used = consumed[key];
                    consumed[key] = used + 1;
                    // El desplazamiento por jugador garantiza figuras distintas dentro del mismo reto.
                    return pool[(used + playerId) % pool.Count];
                }
                var fallback = catalog.Find(category, difficulty);
                if (fallback.Count == 0) fallback = catalog.Find(category, null);
                if (fallback.Count == 0) throw new InvalidOperationException("No hay figuras de la categoria " + category);
                return fallback[rng.Next(0, fallback.Count)];
            }

            static string Key(Category category, Difficulty difficulty)
            {
                return (int)category + ":" + (int)difficulty;
            }
        }
    }
}
