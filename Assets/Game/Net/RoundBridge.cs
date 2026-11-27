using System.Collections.Generic;
using System.Globalization;
using System.Text;
using RobaColores.Game.Core;

namespace RobaColores.Game.Net
{
    // Une la sala (telefonos) con una partida (GameSession) en el modo simultaneo. Es el ANFITRION quien manda:
    // el telefono solo propone pintar o borrar un pixel; aqui se valida con las reglas del nucleo (inventario,
    // bloqueo, fin de ronda) y se le contesta con el estado real. Quien completa la figura primero lo decide
    // el orden en que el anfitrion procesa los mensajes, no el reloj del telefono.
    // El jugador del asiento N es el jugador de la partida con id N - 1.
    public sealed class RoundBridge
    {
        readonly Room room;
        readonly GameSession session;
        readonly string[] palette;
        string lastWait = "";
        float timeAccumulator;
        bool active;

        public RoundBridge(Room room, GameSession session, IList<string> paletteHex)
        {
            this.room = room; this.session = session;
            palette = new string[paletteHex.Count];
            paletteHex.CopyTo(palette, 0);
        }

        static int PlayerOf(int seat) { return seat - 1; }
        static int SeatOf(int playerId) { return playerId + 1; }

        // ---------------- Ronda ----------------

        // Llamar cuando empieza un minijuego: cada participante recibe la cuadricula, la paleta y sus unidades.
        public void BeginRound()
        {
            var round = session.Round;
            if (round == null) return;
            active = true;
            timeAccumulator = 0f;
            foreach (int pid in round.ParticipantIds) SendRound(pid);
        }

        void SendRound(int pid)
        {
            var round = session.Round;
            if (round == null || !round.IsParticipant(pid)) return;
            var grid = round.GridOf(pid);
            var cells = new int[grid.Width * grid.Height];
            for (int y = 0; y < grid.Height; y++)
                for (int x = 0; x < grid.Width; x++) cells[y * grid.Width + x] = grid.Get(x, y);
            var sb = new StringBuilder("{\"t\":\"round\",\"w\":");
            sb.Append(grid.Width).Append(",\"h\":").Append(grid.Height)
              .Append(",\"palette\":").Append(MiniJson.StringList(palette))
              .Append(",\"units\":").Append(MiniJson.IntList(session.GetPlayer(pid).Inventory.Snapshot()))
              .Append(",\"left\":").Append(Seconds(round.TimeRemaining))
              .Append(",\"lock\":").Append(Seconds(round.LockRemaining(pid)))
              .Append(",\"cells\":").Append(MiniJson.IntList(cells)).Append('}');
            room.Send(SeatOf(pid), sb.ToString());
        }

        static string Seconds(float s) { return ((int)System.Math.Ceiling(s)).ToString(CultureInfo.InvariantCulture); }

        // Llamar cuando termina el minijuego (evento MinigameFinished): resultado para cada telefono.
        public void EndRound()
        {
            var round = session.Round;
            active = false;
            int winnerSeat = 0;
            if (session.RoundWinners.Count > 0 && session.Config.Mode == GameMode.Simultaneo) winnerSeat = SeatOf(session.RoundWinners[0]);
            string reason = round != null && round.Reason == FinishReason.Completed ? "completed" : "timeout";
            foreach (var s in room.Seats)
                room.Send(s, "{\"t\":\"end\",\"reason\":\"" + reason + "\",\"winner\":" + winnerSeat + ",\"you\":" + (winnerSeat == s.Number ? "true" : "false") + "}");
            lastWait = "";
        }

        // Mensaje de espera para todos los telefonos (turno de otro jugador, tirada de dado...).
        public void Waiting(string text)
        {
            lastWait = text;
            room.Broadcast("{\"t\":\"wait\",\"text\":" + MiniJson.Quote(text) + "}");
        }

        public void GameOver(int winnerPlayerId)
        {
            active = false;
            int winnerSeat = winnerPlayerId >= 0 ? SeatOf(winnerPlayerId) : 0;
            foreach (var s in room.Seats)
                room.Send(s, "{\"t\":\"over\",\"winner\":" + winnerSeat + ",\"you\":" + (winnerSeat == s.Number ? "true" : "false") + "}");
        }

        // El jugador se quedo fuera (no volvio en el plazo): se le avisa por si su telefono regresa.
        public void Out(int playerId) { room.Send(SeatOf(playerId), "{\"t\":\"out\"}"); }

        // ---------------- Mensajes de los telefonos ----------------

        public void Handle(IList<RoomEvent> events)
        {
            foreach (var e in events)
            {
                switch (e.Type)
                {
                    case RoomEventType.Paint:
                    case RoomEventType.Erase:
                        Apply(e);
                        break;
                    case RoomEventType.Reconnected:
                    case RoomEventType.Joined:
                        if (active) SendRound(PlayerOf(e.Seat));
                        else if (lastWait.Length > 0) room.Send(e.Seat, "{\"t\":\"wait\",\"text\":" + MiniJson.Quote(lastWait) + "}");
                        break;
                }
            }
        }

        void Apply(RoomEvent e)
        {
            int pid = PlayerOf(e.Seat);
            var round = session.Round;
            if (session.Phase != GamePhase.MinigameRunning || round == null || !round.IsParticipant(pid)) return;
            var grid = round.GridOf(pid);
            if (!grid.InBounds(e.X, e.Y)) return;

            PaintResult result = e.Type == RoomEventType.Paint ? round.TryPaint(pid, e.X, e.Y, e.Color) : round.TryErase(pid, e.X, e.Y);
            string why = result == PaintResult.Ok || result == PaintResult.NoChange ? "" :
                         result == PaintResult.NoUnits ? "units" : result == PaintResult.Locked ? "lock" : result == PaintResult.Finished ? "end" : "bad";
            // Se contesta siempre con el valor REAL de la celda y las unidades: el telefono nunca dibuja por su cuenta.
            room.Send(e.Seat, "{\"t\":\"cell\",\"x\":" + e.X + ",\"y\":" + e.Y + ",\"c\":" + grid.Get(e.X, e.Y) +
                              ",\"units\":" + MiniJson.IntList(session.GetPlayer(pid).Inventory.Snapshot()) + ",\"why\":\"" + why + "\"}");
        }

        // Reloj de la ronda para los telefonos (una vez por segundo).
        public void Tick(float dt)
        {
            if (!active || session.Round == null) return;
            timeAccumulator += dt;
            if (timeAccumulator < 1f) return;
            timeAccumulator = 0f;
            var round = session.Round;
            foreach (int pid in round.ParticipantIds)
                room.Send(SeatOf(pid), "{\"t\":\"time\",\"left\":" + Seconds(round.TimeRemaining) + ",\"lock\":" + Seconds(round.LockRemaining(pid)) + "}");
        }
    }
}
