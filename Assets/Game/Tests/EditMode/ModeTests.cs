using System;
using System.Collections.Generic;
using NUnit.Framework;
using RobaColores.Game.Core;

namespace RobaColores.Game.Tests
{
    // Aleatorio que alterna valores dentro del rango: evita empates eternos en el dado de orden.
    sealed class AlternatingRandom : IRandom
    {
        int calls;
        public int Next(int minInclusive, int maxExclusive)
        {
            int span = Math.Max(1, maxExclusive - minInclusive);
            int value = minInclusive + ((calls++) % span);
            return value;
        }
    }

    public class ModeTests
    {
        static FigureCatalog BigCatalog()
        {
            var c = new FigureCatalog();
            foreach (Category cat in Enum.GetValues(typeof(Category)))
                foreach (Difficulty diff in Enum.GetValues(typeof(Difficulty)))
                    for (int i = 0; i < 6; i++)
                        c.Add(new FigureDefinition
                        {
                            Id = "fig_" + cat + "_" + diff + "_" + i,
                            Name = "Figura " + i,
                            Category = cat,
                            Difficulty = diff,
                            Width = 2,
                            Height = 2,
                            Cells = new[] { i, i, -1, -1 }
                        });
            return c;
        }

        static GameSession Session(GameMode mode, int players)
        {
            var cfg = new GameConfig { Mode = mode };
            var s = new GameSession(cfg, Fixtures.SmallBoard(), BigCatalog(), new AlternatingRandom());
            for (int i = 0; i < players; i++) s.AddPlayer("J" + i, i);
            return s;
        }

        static void ReachMinigame(GameSession s)
        {
            s.StartGame();
            while (s.Phase == GamePhase.AwaitingOrderRoll) s.RollOrderDie();
            for (int guard = 0; guard < 40 && s.Phase != GamePhase.MinigameRunning; guard++)
            {
                if (s.Phase == GamePhase.AwaitingPathChoice) s.ChoosePath(s.PathOptions[0]);
                else if (s.Phase == GamePhase.AwaitingMoveRoll) s.RollMoveDie();
                else break;
            }
            Assert.AreEqual(GamePhase.MinigameRunning, s.Phase);
        }

        static void PaintAll(MinigameRound round, int playerId)
        {
            var own = round.FigureOf(playerId);
            for (int y = 0; y < own.Height; y++)
                for (int x = 0; x < own.Width; x++)
                    if (own.CellAt(x, y) >= 0)
                        Assert.AreEqual(PaintResult.Ok, round.TryPaint(playerId, x, y, own.CellAt(x, y)));
        }

        [Test]
        public void TurnBased_EveryoneGetsDifferentFigureOfSameChallenge()
        {
            var s = Session(GameMode.TurnBased, 3);
            ReachMinigame(s);
            var round = s.Round;
            Assert.AreEqual(GameMode.TurnBased, round.Mode);
            var ids = new List<int>(round.ParticipantIds);
            Assert.AreEqual(3, ids.Count, "El robo de filas necesita oponentes dentro del reto.");

            var figures = new List<string>();
            foreach (var id in ids)
            {
                var own = round.FigureOf(id);
                Assert.AreEqual(round.Category, own.Category);
                figures.Add(own.Id);
            }
            Assert.AreEqual(3, new HashSet<string>(figures).Count, "Cada jugador debe tener su propia figura.");

            // Uno por uno: solo se puede pintar la cuadricula del jugador en turno.
            for (int i = 0; i < ids.Count; i++)
            {
                int current = round.ActiveTurnPlayerId;
                Assert.IsTrue(ids.Contains(current));
                foreach (int other in ids)
                    if (other != current)
                        Assert.AreEqual(PaintResult.Finished, round.TryPaint(other, 0, 0, 0));
                PaintAll(round, current);
                Assert.IsTrue(s.PressFinish(current));
                if (i < ids.Count - 1) Assert.IsFalse(round.Finished);
            }
            Assert.IsTrue(round.Finished);
        }

        [Test]
        public void Simultaneous_UsesArrivalOrderAndAllowsOnlyFourPlayers()
        {
            var s = Session(GameMode.Simultaneous, 4);
            s.StartGame();
            Assert.AreEqual(GamePhase.AwaitingMoveRoll, s.Phase, "En simultáneo no hay dado de orden.");
            CollectionAssert.AreEqual(new[] { 0, 1, 2, 3 }, new List<int>(s.TurnOrder));

            var tooMany = Session(GameMode.Simultaneous, 5);
            Assert.Throws<InvalidOperationException>(() => tooMany.StartGame());
        }

        [Test]
        public void Simultaneous_AllPlayersShareFigureAndFirstFinisherWins()
        {
            var s = Session(GameMode.Simultaneous, 4);
            ReachMinigame(s);
            var round = s.Round;
            Assert.AreEqual(GameMode.Simultaneous, round.Mode);
            Assert.AreEqual(4, new List<int>(round.ParticipantIds).Count);
            foreach (var id in round.ParticipantIds) Assert.AreSame(round.Figure, round.FigureOf(id));

            int finisher = new List<int>(round.ParticipantIds)[2];
            PaintAll(round, finisher);
            Assert.IsTrue(s.PressFinish(finisher));
            CollectionAssert.AreEqual(new[] { finisher }, new List<int>(s.RoundWinners));
        }

        [Test]
        public void Simultaneous_BadFinisherDoesNotWinEvenIfSomeoneElsePaintedWell()
        {
            var s = Session(GameMode.Simultaneous, 3);
            ReachMinigame(s);
            var round = s.Round;
            var ids = new List<int>(round.ParticipantIds);
            PaintAll(round, ids[1]);                 // otro jugador dibuja la figura completa
            Assert.IsTrue(s.PressFinish(ids[0]));    // pero quien pulsa primero no pinta nada
            CollectionAssert.IsEmpty(new List<int>(s.RoundWinners));
        }

        [Test]
        public void TurnBased_EachPlayerHasHisOwnThirtySeconds()
        {
            var s = Session(GameMode.TurnBased, 3);
            ReachMinigame(s);
            var r = s.Round;
            int first = r.ActiveTurnPlayerId;

            s.Tick(29f);
            Assert.IsFalse(r.Finished);
            Assert.AreEqual(1f, r.TimeRemainingFor(first), 1e-4f);
            s.Tick(1f);
            Assert.IsTrue(r.IsPlayerDone(first), "agotar el turno cierra solo la cuadricula de ese jugador");
            Assert.IsFalse(r.Finished);
            int second = r.ActiveTurnPlayerId;
            Assert.AreNotEqual(first, second);
            Assert.AreEqual(30f, r.TimeRemainingFor(second), 1e-4f, "el siguiente empieza con 30 s propios");
        }

        [Test]
        public void EmptyFinishPenalizesFiftyPixelsAndRetreatsOnlyTheRoller()
        {
            var s = Session(GameMode.TurnBased, 3);
            s.StartGame();
            while (s.Phase == GamePhase.AwaitingOrderRoll) s.RollOrderDie();
            var origins = new Dictionary<int, int>();
            for (int guard = 0; guard < 40 && s.Phase != GamePhase.MinigameRunning; guard++)
            {
                if (s.Phase == GamePhase.AwaitingPathChoice) s.ChoosePath(s.PathOptions[0]);
                else if (s.Phase == GamePhase.AwaitingMoveRoll)
                {
                    origins[s.CurrentPlayer.Id] = s.CurrentPlayer.TileId;
                    s.RollMoveDie();
                }
                else break;
            }
            Assert.AreEqual(GamePhase.MinigameRunning, s.Phase);

            var r = s.Round;
            var ids = new List<int>(r.ParticipantIds);
            int roller = r.ActiveTurnPlayerId;
            var before = new Dictionary<int, int>();
            var tiles = new Dictionary<int, int>();
            foreach (int id in ids) { before[id] = s.GetPlayer(id).Inventory.Total; tiles[id] = s.GetPlayer(id).TileId; }
            int origin = origins.ContainsKey(roller) ? origins[roller] : 0;

            Assert.IsTrue(s.PressFinish(roller), "entregar en blanco sigue siendo una entrega valida");
            Assert.AreEqual(before[roller] - 50, s.GetPlayer(roller).Inventory.Total);
            Assert.AreEqual(origin, s.GetPlayer(roller).TileId, "quien tiro el dado vuelve a su casilla anterior");
            bool notified = false;
            foreach (var e in s.Log)
                if (e.Type == GameEventType.EmptyMinigamePenalty)
                {
                    notified = true;
                    Assert.AreEqual(50, e.A);
                    Assert.AreEqual("RETROCEDE", e.Text);
                }
            Assert.IsTrue(notified);

            int other = r.ActiveTurnPlayerId;
            Assert.IsTrue(s.PressFinish(other));
            Assert.AreEqual(before[other] - 50, s.GetPlayer(other).Inventory.Total);
            Assert.AreEqual(tiles[other], s.GetPlayer(other).TileId, "los demas solo pierden pixeles");
        }

        [Test]
        public void MinigameRound_EvaluatesWithEachPlayersOwnFigure()
        {
            var cfg = new GameConfig();
            var session = new GameSession(cfg, Fixtures.SmallBoard(), BigCatalog(), new AlternatingRandom());
            var a = session.AddPlayer("A", 0);
            var b = session.AddPlayer("B", 1);
            var fa = Fixtures.Figure("own_a", Category.Animales, Difficulty.Facil, 0, 0, -1, -1);
            var fb = Fixtures.Figure("own_b", Category.Animales, Difficulty.Facil, 4, 4, -1, -1);
            var own = new Dictionary<int, FigureDefinition> { { a.Id, fa }, { b.Id, fb } };
            var round = new MinigameRound(fa, Category.Animales, new[] { a, b }, 30f, cfg.PaletteSize, GameMode.TurnBased, own);

            Assert.AreSame(fa, round.FigureOf(a.Id));
            Assert.AreSame(fb, round.FigureOf(b.Id));
            round.ActivatePlayer(b.Id);
            Assert.AreEqual(PaintResult.Ok, round.TryPaint(b.Id, 0, 0, 4));
            Assert.AreEqual(PaintResult.Ok, round.TryPaint(b.Id, 1, 0, 4));
            var scores = round.Evaluate(cfg.Score);
            Assert.AreEqual(100.0, scores[b.Id].Score, 1e-6);
            Assert.AreEqual(0.0, scores[a.Id].Score, 1e-6);
        }
    }
}
