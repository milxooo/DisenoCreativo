using System;
using System.Collections.Generic;

namespace RobaColores.Game.Core
{
    // Unica fuente de verdad de los recursos de un jugador. La cuadricula y la UI solo consultan o piden operaciones.
    public sealed class Inventory
    {
        readonly int[] units;

        public Inventory(int colorCount, int initialUnitsPerColor)
        {
            if (colorCount <= 0 || initialUnitsPerColor < 0) throw new ArgumentException();
            units = new int[colorCount];
            for (int i = 0; i < colorCount; i++) units[i] = initialUnitsPerColor;
        }

        public int ColorCount { get { return units.Length; } }
        public int Get(int color) { return units[color]; }

        public int Total
        {
            get { int t = 0; foreach (var u in units) t += u; return t; }
        }

        public bool Has(int color, int amount) { return color >= 0 && color < units.Length && amount >= 0 && units[color] >= amount; }

        // Resta unidades si las hay. Nunca deja cantidades negativas.
        public bool TryTake(int color, int amount)
        {
            if (!Has(color, amount)) return false;
            units[color] -= amount;
            return true;
        }

        public void Add(int color, int amount)
        {
            if (color < 0 || color >= units.Length || amount < 0) throw new ArgumentException();
            units[color] += amount;
        }

        public int[] Snapshot() { return (int[])units.Clone(); }

        public bool CanCover(int[] required)
        {
            for (int i = 0; i < required.Length; i++)
                if (required[i] > 0 && (i >= units.Length || units[i] < required[i])) return false;
            return true;
        }
    }

    public sealed class PlayerState
    {
        public int Id;
        public string Name;
        public int CharacterId;
        public int TileId;
        public Inventory Inventory;
        public bool Disqualified;
        public bool SkipNextTurn;          // turno perdido pendiente (se consume al empezar su siguiente turno)
        public float PendingTimePenalty;   // segundos de bloqueo al inicio del siguiente minijuego en el que participe
        public bool IsActive { get { return !Disqualified; } }
    }

    public enum PaintResult { Ok, NoChange, Finished, Locked, OutOfBounds, NoUnits, InvalidColor, NotParticipant }

    public enum FinishReason { None, Timeout, PlayerPressed }

    // Un minijuego en curso. Simultaneo: un unico reloj para todos. Por turnos: cada jugador tiene
    // su propio cronometro de 30 s, que solo corre mientras su cuadricula es la visible.
    public sealed class MinigameRound
    {
        readonly Dictionary<int, PlayerState> players = new Dictionary<int, PlayerState>();
        readonly Dictionary<int, PixelGrid> grids = new Dictionary<int, PixelGrid>();
        readonly Dictionary<int, FigureDefinition> figuresByPlayer = new Dictionary<int, FigureDefinition>();
        readonly Dictionary<int, float> lockSeconds = new Dictionary<int, float>();
        readonly Dictionary<int, float> elapsedByPlayer = new Dictionary<int, float>();
        readonly List<int> turnOrder = new List<int>();
        readonly HashSet<int> donePlayers = new HashSet<int>();
        readonly int paletteSize;
        int activeTurnPlayer = -1;

        // Figura de referencia de la pantalla grande. En modo simultaneo es la misma para todos;
        // en modo por turnos cada participante tiene su propia figura (ver FigureOf).
        public FigureDefinition Figure { get; private set; }
        public GameMode Mode { get; private set; }
        public Category Category { get; private set; }
        public float TimeLimit { get; private set; }
        public float Elapsed { get; private set; }
        public bool Finished { get; private set; }
        public FinishReason Reason { get; private set; }
        public int FinishedByPlayerId { get; private set; }
        // Por turnos: unico jugador que puede pintar y cuyo reloj esta corriendo.
        public int ActiveTurnPlayerId { get { return activeTurnPlayer; } }

        // Constructor historico: mantiene el comportamiento original (cualquiera puede terminar para todos).
        public MinigameRound(FigureDefinition figure, Category category, IEnumerable<PlayerState> participants, float timeLimit, int paletteSize)
            : this(figure, category, participants, timeLimit, paletteSize, GameMode.Simultaneous, null)
        {
        }

        public MinigameRound(FigureDefinition figure, Category category, IEnumerable<PlayerState> participants,
            float timeLimit, int paletteSize, GameMode mode, IDictionary<int, FigureDefinition> perPlayerFigures)
        {
            Figure = figure; Category = category; TimeLimit = timeLimit; this.paletteSize = paletteSize;
            Mode = mode;
            FinishedByPlayerId = -1;
            foreach (var p in participants)
            {
                FigureDefinition own;
                if (perPlayerFigures == null || !perPlayerFigures.TryGetValue(p.Id, out own) || own == null) own = figure;
                players[p.Id] = p;
                turnOrder.Add(p.Id);
                figuresByPlayer[p.Id] = own;
                grids[p.Id] = new PixelGrid(own.Width, own.Height);   // cuadricula propia de cada jugador
                lockSeconds[p.Id] = p.PendingTimePenalty;              // penalizacion de la cara 6
                elapsedByPlayer[p.Id] = 0f;
                p.PendingTimePenalty = 0f;
            }
            if (Mode == GameMode.TurnBased && turnOrder.Count > 0) activeTurnPlayer = turnOrder[0];
        }

        public IEnumerable<int> ParticipantIds { get { return players.Keys; } }
        public bool IsParticipant(int playerId) { return players.ContainsKey(playerId); }
        // En modo por turnos cada jugador termina su figura cuando quiere; el reto acaba cuando todos han terminado.
        public bool IsPlayerDone(int playerId) { return donePlayers.Contains(playerId); }
        public int PendingPlayers
        {
            get
            {
                int n = 0;
                foreach (var id in turnOrder) if (!donePlayers.Contains(id)) n++;
                return n;
            }
        }
        // El reloj mostrado en pantalla: en simultaneo es el comun; en por turnos, el del jugador activo.
        public float TimeRemaining
        {
            get
            {
                if (Mode == GameMode.TurnBased && activeTurnPlayer >= 0) return TimeRemainingFor(activeTurnPlayer);
                return Math.Max(0f, TimeLimit - Elapsed);
            }
        }
        public float TimeRemainingFor(int playerId)
        {
            if (Mode != GameMode.TurnBased || !elapsedByPlayer.ContainsKey(playerId))
                return Math.Max(0f, TimeLimit - Elapsed);
            return Math.Max(0f, TimeLimit - elapsedByPlayer[playerId]);
        }
        public float LockRemaining(int playerId)
        {
            float time = Mode == GameMode.TurnBased && elapsedByPlayer.ContainsKey(playerId)
                ? elapsedByPlayer[playerId] : Elapsed;
            if (!lockSeconds.ContainsKey(playerId)) return 0f;
            return Math.Max(0f, lockSeconds[playerId] - time);
        }
        public PixelGrid GridOf(int playerId) { return grids[playerId]; }
        public FigureDefinition FigureOf(int playerId)
        {
            FigureDefinition f;
            return figuresByPlayer.TryGetValue(playerId, out f) && f != null ? f : Figure;
        }
        // Cierta cuando el jugador no ha puesto ni un solo color en su cuadricula.
        public bool IsGridEmpty(int playerId)
        {
            PixelGrid grid;
            if (!grids.TryGetValue(playerId, out grid)) return true;
            foreach (var c in grid.CountsByColor(paletteSize)) if (c > 0) return false;
            return true;
        }

        // Orden de relevo dentro del minijuego (el orden de turno de la partida). No cambia la lista
        // de participantes, que se mantiene estable para las figuras y el robo de filas.
        public void SetTurnOrder(IEnumerable<int> order)
        {
            turnOrder.Clear();
            foreach (int id in order) if (players.ContainsKey(id)) turnOrder.Add(id);
            foreach (int id in players.Keys) if (!turnOrder.Contains(id)) turnOrder.Add(id);
        }

        // El nucleo decide quien dibuja ahora; la vista solo refleja este valor.
        public void ActivatePlayer(int playerId)
        {
            if (Mode == GameMode.TurnBased && players.ContainsKey(playerId) && !donePlayers.Contains(playerId))
                activeTurnPlayer = playerId;
        }

        public void Tick(float deltaSeconds)
        {
            if (Finished || deltaSeconds <= 0f) return;
            Elapsed += deltaSeconds;
            if (Mode != GameMode.TurnBased)
            {
                if (Elapsed >= TimeLimit) Finish(FinishReason.Timeout, -1);
                return;
            }
            // Solo corre el cronometro del jugador visible; al agotarse se pasa al siguiente
            // y el sobrante del delta se aplica a ese turno (util para saltos de tiempo grandes).
            float left = deltaSeconds;
            while (left > 0f && activeTurnPlayer >= 0 && !donePlayers.Contains(activeTurnPlayer))
            {
                float need = TimeLimit - elapsedByPlayer[activeTurnPlayer];
                if (left < need) { elapsedByPlayer[activeTurnPlayer] += left; return; }
                elapsedByPlayer[activeTurnPlayer] = TimeLimit;
                left -= need;
                donePlayers.Add(activeTurnPlayer);
                AdvanceActivePlayer();
            }
            if (PendingPlayers == 0) Finish(FinishReason.Timeout, -1);
        }

        void AdvanceActivePlayer()
        {
            if (Mode != GameMode.TurnBased || turnOrder.Count == 0) return;
            int start = turnOrder.IndexOf(activeTurnPlayer);
            for (int i = 1; i <= turnOrder.Count; i++)
            {
                int id = turnOrder[(start + i) % turnOrder.Count];
                if (!donePlayers.Contains(id)) { activeTurnPlayer = id; return; }
            }
            activeTurnPlayer = -1;
        }

        // Simultaneo: cualquiera puede terminar y acaba para todos (gana el primero).
        // Por turnos: solo termina ese jugador; el reto acaba cuando todos han terminado.
        public bool PressFinish(int playerId)
        {
            if (Finished || !players.ContainsKey(playerId) || donePlayers.Contains(playerId)) return false;
            if (Mode == GameMode.TurnBased && playerId != activeTurnPlayer) return false;
            if (Mode == GameMode.Simultaneous)
            {
                Finish(FinishReason.PlayerPressed, playerId);
                return true;
            }
            donePlayers.Add(playerId);
            AdvanceActivePlayer();
            if (PendingPlayers == 0) Finish(FinishReason.PlayerPressed, playerId);
            return true;
        }

        void Finish(FinishReason reason, int byPlayer)
        {
            Finished = true; Reason = reason; FinishedByPlayerId = byPlayer;
            if (Elapsed > TimeLimit) Elapsed = TimeLimit;
        }

        // Pintar o cambiar un pixel. Regla: pintar consume 1 unidad del color nuevo; si la celda ya tenia otro color,
        // se devuelve esa unidad (cambiar no cuesta dos). Al terminar el minijuego lo gastado queda gastado.
        public PaintResult TryPaint(int playerId, int x, int y, int color)
        {
            if (!players.ContainsKey(playerId)) return PaintResult.NotParticipant;
            if (Finished || donePlayers.Contains(playerId)) return PaintResult.Finished;
            if (Mode == GameMode.TurnBased && playerId != activeTurnPlayer) return PaintResult.Finished;
            if (LockRemaining(playerId) > 0f) return PaintResult.Locked;
            var grid = grids[playerId];
            if (!grid.InBounds(x, y)) return PaintResult.OutOfBounds;
            if (color < 0 || color >= paletteSize) return PaintResult.InvalidColor;

            int old = grid.Get(x, y);
            if (old == color) return PaintResult.NoChange;
            var inv = players[playerId].Inventory;
            if (!inv.TryTake(color, 1)) return PaintResult.NoUnits;
            if (old >= 0) inv.Add(old, 1);
            grid.SetInternal(x, y, color);
            return PaintResult.Ok;
        }

        public PaintResult TryErase(int playerId, int x, int y)
        {
            if (!players.ContainsKey(playerId)) return PaintResult.NotParticipant;
            if (Finished || donePlayers.Contains(playerId)) return PaintResult.Finished;
            if (Mode == GameMode.TurnBased && playerId != activeTurnPlayer) return PaintResult.Finished;
            if (LockRemaining(playerId) > 0f) return PaintResult.Locked;
            var grid = grids[playerId];
            if (!grid.InBounds(x, y)) return PaintResult.OutOfBounds;
            int old = grid.Get(x, y);
            if (old < 0) return PaintResult.NoChange;
            players[playerId].Inventory.Add(old, 1);
            grid.SetInternal(x, y, PixelGrid.Empty);
            return PaintResult.Ok;
        }

        public Dictionary<int, EvaluationResult> Evaluate(ScoreWeights weights)
        {
            var res = new Dictionary<int, EvaluationResult>();
            foreach (var kv in grids) res[kv.Key] = FigureEvaluator.Evaluate(FigureOf(kv.Key), kv.Value, weights);
            return res;
        }

        internal void ClearRowInternal(int playerId, int row) { grids[playerId].ClearRow(row); }
    }
}
