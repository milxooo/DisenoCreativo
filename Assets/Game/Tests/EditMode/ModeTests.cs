using System.Collections.Generic;
using NUnit.Framework;
using RobaColores.Game.Core;

namespace RobaColores.Game.Tests
{
    // Pruebas de los modos de juego Turnos y Simultaneo y de las figuras que no se repiten seguidas.
    public class ModeTests
    {
        // Tablero lineal: 0 INICIO -> 1 (Rojo) -> 2 (Verde) -> 3 META.
        static BoardGraph LineBoard()
        {
            var b = new BoardGraph();
            b.Add(new BoardTile { Id = 0, Name = "S", Color = TileColor.Rojo, IsStart = true });
            b.Add(new BoardTile { Id = 1, Name = "T1", Color = TileColor.Rojo });
            b.Add(new BoardTile { Id = 2, Name = "T2", Color = TileColor.Verde });
            b.Add(new BoardTile { Id = 3, Name = "M", Color = TileColor.Negro, IsFinish = true });
            b.Connect(0, 1); b.Connect(1, 2); b.Connect(2, 3);
            return b;
        }

        static GameSession NewSession(GameMode mode, int players, IRandom rng)
        {
            var cfg = new GameConfig { Mode = mode, MinPlayers = 2, MaxPlayers = 6 };
            var s = new GameSession(cfg, LineBoard(), Fixtures.Catalog(), rng);
            for (int i = 0; i < players; i++) s.AddPlayer("J" + i, i);
            return s;
        }

        // La figura de prueba es 2x2: [0 1 / 1 vacio].
        static void PaintPerfect(MinigameRound round, int playerId)
        {
            var f = round.Figure;
            for (int y = 0; y < f.Height; y++)
                for (int x = 0; x < f.Width; x++)
                    if (f.CellAt(x, y) >= 0) Assert.AreEqual(PaintResult.Ok, round.TryPaint(playerId, x, y, f.CellAt(x, y)));
        }

        // ---------------- Figuras sin repetir seguidas ----------------

        [Test]
        public void PickAvoiding_NeverRepeatsThePreviousFigure()
        {
            var catalog = new FigureCatalog();
            for (int i = 0; i < 3; i++) catalog.Add(Fixtures.Figure("f" + i, Category.Animales, Difficulty.Facil, 0, 1, 1, -1));
            var rng = new SystemRandomSource(7);
            var recent = new List<string>();
            string previous = null;
            for (int n = 0; n < 200; n++)
            {
                var f = catalog.PickAvoiding(Category.Animales, Difficulty.Facil, recent, rng);
                Assert.AreNotEqual(previous, f.Id, "Se repitio la figura en la entrega " + n);
                previous = f.Id;
                recent.Add(f.Id);
                if (recent.Count > 6) recent.RemoveAt(0);
            }
        }

        [Test]
        public void PickAvoiding_PrefersNotRecentlyUsedFigures()
        {
            var catalog = new FigureCatalog();
            for (int i = 0; i < 4; i++) catalog.Add(Fixtures.Figure("f" + i, Category.Animales, Difficulty.Facil, 0, 1, 1, -1));
            var rng = new SystemRandomSource(3);
            var recent = new List<string>();
            var firstFour = new HashSet<string>();
            for (int n = 0; n < 4; n++)
            {
                var f = catalog.PickAvoiding(Category.Animales, Difficulty.Facil, recent, rng);
                firstFour.Add(f.Id);
                recent.Add(f.Id);
            }
            Assert.AreEqual(4, firstFour.Count, "Las cuatro primeras figuras deberian ser distintas entre si.");
        }

        [Test]
        public void PickAvoiding_WithASingleFigureReturnsIt()
        {
            var catalog = Fixtures.Catalog();
            var f = catalog.PickAvoiding(Category.Animales, Difficulty.Facil, new List<string> { "test_Animales" }, new SystemRandomSource(1));
            Assert.AreEqual("test_Animales", f.Id);
        }

        // ---------------- Modo Turnos ----------------

        [Test]
        public void Turnos_OnlyTheCurrentPlayerPlaysTheFigure_WithTheTurnTime()
        {
            // orden: J0=6, J1=1 -> empieza J0. Dado de movimiento cara 0 (avanza 1). Figura: indice 0.
            var s = NewSession(GameMode.Turnos, 2, new QueueRandom(6, 1, 0, 0));
            s.StartGame();
            s.RollMoveDie();
            Assert.AreEqual(GamePhase.MinigameRunning, s.Phase);
            CollectionAssert.AreEqual(new[] { 0 }, new List<int>(s.Round.ParticipantIds));
            Assert.AreEqual(60f, s.Round.TimeLimit, 1e-4);
            Assert.IsFalse(s.Round.EndOnCompletion);
        }

        [Test]
        public void Turnos_ScoreAccumulatesAndTheTurnPasses_WithoutRobbery()
        {
            var s = NewSession(GameMode.Turnos, 2, new QueueRandom(6, 1, 0, 0));
            s.StartGame();
            s.RollMoveDie();
            PaintPerfect(s.Round, 0);
            s.PressFinish(0);
            Assert.AreEqual(100.0, s.GetPlayer(0).TotalScore, 1e-6);
            Assert.AreEqual(GamePhase.AwaitingMoveRoll, s.Phase);
            Assert.AreEqual(1, s.CurrentPlayer.Id);
            Assert.AreEqual(200 * 8, s.GetPlayer(1).Inventory.Total, "Nadie roba en el modo por turnos.");
        }

        [Test]
        public void Turnos_FirstToFinishOpensALastLap_AndOnlyFinishersCanWin()
        {
            // J0 avanza 4 y llega a la meta. J1 (ultima vuelta) saca 1 y juega una figura perfecta, pero no llega: gana J0.
            var s = NewSession(GameMode.Turnos, 2, new QueueRandom(6, 1, 3, 0, 0));
            s.StartGame();
            s.RollMoveDie();
            Assert.IsTrue(s.GetPlayer(0).Finished);
            Assert.AreEqual(GamePhase.AwaitingMoveRoll, s.Phase);
            Assert.AreEqual(1, s.CurrentPlayer.Id, "La partida no termina: J1 tiene su ultima vuelta.");
            s.RollMoveDie();
            PaintPerfect(s.Round, 1);
            s.PressFinish(1);
            Assert.AreEqual(GamePhase.GameOver, s.Phase);
            Assert.AreEqual(OutcomeKind.WinByScore, s.Outcome.Kind);
            Assert.AreEqual(0, s.Outcome.WinnerId);
        }

        [Test]
        public void Turnos_BestTotalScoreAmongFinishersWins()
        {
            // J0 juega 1 figura sin pintar (0 puntos), J1 juega 1 figura perfecta (100). Luego ambos llegan a la meta: gana J1.
            var s = NewSession(GameMode.Turnos, 2, new QueueRandom(6, 1, 0, 0, 0, 0, 3, 3));
            s.StartGame();
            s.RollMoveDie(); s.PressFinish(0);               // J0: tile 1, 0 puntos
            s.RollMoveDie(); PaintPerfect(s.Round, 1); s.PressFinish(1);   // J1: tile 1, 100 puntos
            s.RollMoveDie();                                  // J0: llega a la meta (de 1 a 3 con 4 pasos)
            Assert.AreEqual(GamePhase.AwaitingMoveRoll, s.Phase);
            s.RollMoveDie();                                  // J1: llega a la meta en su ultima vuelta
            Assert.AreEqual(GamePhase.GameOver, s.Phase);
            Assert.AreEqual(OutcomeKind.WinByScore, s.Outcome.Kind);
            Assert.AreEqual(1, s.Outcome.WinnerId);
        }

        // ---------------- Modo Simultaneo ----------------

        [Test]
        public void Simultaneo_AllPlayersPlay_AndTheFirstToCompleteWins()
        {
            // J0=6, J1=3, J2=1 -> orden J0, J1, J2. Cara 0 y figura 0.
            var s = NewSession(GameMode.Simultaneo, 3, new QueueRandom(6, 3, 1, 0, 0));
            s.StartGame();
            s.RollMoveDie();
            Assert.AreEqual(GamePhase.MinigameRunning, s.Phase);
            Assert.AreEqual(3, new List<int>(s.Round.ParticipantIds).Count);
            Assert.IsTrue(s.Round.EndOnCompletion);

            PaintPerfect(s.Round, 2);   // J2 completa primero
            Assert.IsTrue(s.Round.Finished);
            Assert.AreEqual(FinishReason.Completed, s.Round.Reason);
            Assert.AreEqual(2, s.Round.FinishedByPlayerId);
            Assert.AreEqual(PaintResult.Finished, s.Round.TryPaint(1, 0, 0, 0), "Quien llega despues ya no puede pintar.");
            s.Tick(0.01f);   // el bucle del juego cierra la ronda en el siguiente fotograma
            CollectionAssert.AreEqual(new[] { 2 }, new List<int>(s.RoundWinners));
            Assert.AreEqual(GamePhase.AwaitingRowSelection, s.Phase);
        }

        [Test]
        public void Simultaneo_PartialOrWrongDrawingDoesNotEndTheRound()
        {
            var s = NewSession(GameMode.Simultaneo, 2, new QueueRandom(6, 1, 0, 0));
            s.StartGame();
            s.RollMoveDie();
            s.Round.TryPaint(0, 0, 0, 0);
            s.Round.TryPaint(1, 1, 1, 3);   // pixel donde la figura esta vacia
            Assert.IsFalse(s.Round.Finished);
            Assert.AreEqual(GamePhase.MinigameRunning, s.Phase);
        }

        [Test]
        public void Simultaneo_ErasingAnExtraPixelCanCompleteTheFigure()
        {
            var s = NewSession(GameMode.Simultaneo, 2, new QueueRandom(6, 1, 0, 0));
            s.StartGame();
            s.RollMoveDie();
            s.Round.TryPaint(0, 1, 1, 3);               // pixel de mas
            s.Round.TryPaint(0, 0, 0, 0); s.Round.TryPaint(0, 1, 0, 1); s.Round.TryPaint(0, 0, 1, 1);
            Assert.IsFalse(s.Round.Finished);
            s.Round.TryErase(0, 1, 1);
            Assert.IsTrue(s.Round.Finished);
            Assert.AreEqual(0, s.Round.FinishedByPlayerId);
        }

        [Test]
        public void Simultaneo_NobodyCompletes_NoWinnerAndTheGameContinues()
        {
            var s = NewSession(GameMode.Simultaneo, 2, new QueueRandom(6, 1, 0, 0));
            s.StartGame();
            s.RollMoveDie();
            s.Round.TryPaint(0, 0, 0, 0);
            s.Tick(1000f);
            Assert.AreEqual(0, s.RoundWinners.Count);
            Assert.AreEqual(GamePhase.AwaitingMoveRoll, s.Phase);
            Assert.AreEqual(1, s.CurrentPlayer.Id);
        }

        [Test]
        public void Simultaneo_WinnerStealsARowAndInventoryIsConserved()
        {
            var s = NewSession(GameMode.Simultaneo, 2, new QueueRandom(6, 1, 0, 0));
            s.StartGame();
            s.RollMoveDie();
            s.Round.TryPaint(1, 0, 0, 0);               // J1 pinta un pixel rojo en la fila 0
            PaintPerfect(s.Round, 0);                   // J0 completa
            s.Tick(0.01f);
            int before = s.GetPlayer(0).Inventory.Total + s.GetPlayer(1).Inventory.Total;
            var sel = new Dictionary<int, IDictionary<int, int>> { { 0, new Dictionary<int, int> { { 1, 0 } } } };
            s.ResolveRewards(sel);
            Assert.AreEqual(before + 1, s.GetPlayer(0).Inventory.Total + s.GetPlayer(1).Inventory.Total, "Roba la unidad de la fila: nada se crea ni se pierde salvo lo ya gastado.");
        }

        // ---------------- Abandono ----------------

        [Test]
        public void Forfeit_OfTheCurrentPlayerPassesTheTurn()
        {
            var s = NewSession(GameMode.Simultaneo, 3, new QueueRandom(6, 3, 1));
            s.StartGame();
            Assert.AreEqual(0, s.CurrentPlayer.Id);
            s.Forfeit(0);
            Assert.AreEqual(GamePhase.AwaitingMoveRoll, s.Phase);
            Assert.AreEqual(1, s.CurrentPlayer.Id);
            Assert.IsTrue(s.GetPlayer(0).Disqualified);
        }

        [Test]
        public void Forfeit_LeavingOnlyOnePlayerEndsTheGame()
        {
            var s = NewSession(GameMode.Simultaneo, 2, new QueueRandom(6, 1));
            s.StartGame();
            s.Forfeit(1);
            Assert.AreEqual(GamePhase.GameOver, s.Phase);
            Assert.AreEqual(OutcomeKind.WinByElimination, s.Outcome.Kind);
            Assert.AreEqual(0, s.Outcome.WinnerId);
        }
    }
}
