using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;

namespace RobaColores.Game.Net
{
    public enum RoomState { Lobby, Playing }

    public enum RoomEventType { Joined, Left, Reconnected, TimedOut, Paint, Erase }

    public sealed class RoomEvent
    {
        public RoomEventType Type;
        public int Seat;           // 1..4
        public int X, Y, Color;    // solo Paint / Erase
        public override string ToString() { return Type + " seat=" + Seat + " (" + X + "," + Y + ") c=" + Color; }
    }

    public sealed class Seat
    {
        public int Number;                      // 1..4, por orden de llegada
        public string Token;                    // identifica al telefono para volver a entrar
        public IClientConnection Connection;
        public bool Connected;
        public float AwayFor;                   // segundos desconectado
        public bool TimedOut;                   // se agoto el plazo de reconexion
    }

    // La sala del modo simultaneo: hasta 4 telefonos, asientos por orden de llegada, reconexion con plazo.
    // Los hilos de red solo encolan (OnConnected / OnMessage / OnDisconnected); todo lo demas ocurre en Update,
    // que se llama desde el hilo principal. Asi el orden en que el anfitrion procesa los mensajes es el orden de llegada.
    public sealed class Room
    {
        public const int MaxSeats = 4;
        public const float JoinTimeoutSeconds = 10f;

        enum Kind { Connect, Message, Disconnect }

        struct Incoming { public Kind Kind; public IClientConnection Conn; public string Text; }

        sealed class Pending { public IClientConnection Conn; public float Age; }

        readonly ConcurrentQueue<Incoming> inbox = new ConcurrentQueue<Incoming>();
        readonly List<Seat> seats = new List<Seat>();
        readonly Dictionary<int, Pending> unjoined = new Dictionary<int, Pending>();

        // Segundos que se guarda el asiento de un telefono desconectado durante la partida.
        public float GraceSeconds = 30f;

        public RoomState State { get; private set; }
        public IList<Seat> Seats { get { return seats; } }
        public int Count { get { return seats.Count; } }

        public int ConnectedCount
        {
            get { int n = 0; foreach (var s in seats) if (s.Connected) n++; return n; }
        }

        public Seat SeatNumber(int number)
        {
            foreach (var s in seats) if (s.Number == number) return s;
            return null;
        }

        // ---------------- Desde los hilos de red ----------------

        public void Attach(LocalWebServer server)
        {
            server.Connected += OnConnected;
            server.Message += OnMessage;
            server.Disconnected += OnDisconnected;
        }

        public void OnConnected(IClientConnection c) { inbox.Enqueue(new Incoming { Kind = Kind.Connect, Conn = c }); }
        public void OnMessage(IClientConnection c, string text) { inbox.Enqueue(new Incoming { Kind = Kind.Message, Conn = c, Text = text }); }
        public void OnDisconnected(IClientConnection c) { inbox.Enqueue(new Incoming { Kind = Kind.Disconnect, Conn = c }); }

        // ---------------- Hilo principal ----------------

        public List<RoomEvent> Update(float dt)
        {
            var events = new List<RoomEvent>();
            Incoming inc;
            while (inbox.TryDequeue(out inc))
            {
                switch (inc.Kind)
                {
                    case Kind.Connect: unjoined[inc.Conn.Id] = new Pending { Conn = inc.Conn }; break;
                    case Kind.Message: HandleMessage(inc.Conn, inc.Text, events); break;
                    case Kind.Disconnect: HandleDisconnect(inc.Conn, events); break;
                }
            }

            foreach (var s in seats.ToArray())
            {
                if (s.Connected || s.TimedOut) continue;
                s.AwayFor += dt;
                if (State == RoomState.Playing && s.AwayFor >= GraceSeconds)
                {
                    s.TimedOut = true;
                    events.Add(new RoomEvent { Type = RoomEventType.TimedOut, Seat = s.Number });
                }
            }

            List<int> stale = null;
            foreach (var kv in unjoined)
            {
                kv.Value.Age += dt;
                if (kv.Value.Age > JoinTimeoutSeconds) { if (stale == null) stale = new List<int>(); stale.Add(kv.Key); }
            }
            if (stale != null)
                foreach (var id in stale) { unjoined[id].Conn.Close(); unjoined.Remove(id); }
            return events;
        }

        // Cierra el registro: nadie nuevo puede entrar. Los asientos desconectados en la sala de espera se descartan.
        public int Start()
        {
            for (int i = seats.Count - 1; i >= 0; i--) if (!seats[i].Connected) seats.RemoveAt(i);
            Renumber();
            State = RoomState.Playing;
            foreach (var s in seats) Send(s, "{\"t\":\"started\",\"seat\":" + s.Number + "}");
            return seats.Count;
        }

        public void Send(Seat seat, string json)
        {
            if (seat == null || !seat.Connected || seat.Connection == null || !seat.Connection.IsOpen) return;
            seat.Connection.Send(json);
        }

        public void Send(int seatNumber, string json) { Send(SeatNumber(seatNumber), json); }

        public void Broadcast(string json) { foreach (var s in seats) Send(s, json); }

        public void Close()
        {
            foreach (var s in seats) if (s.Connection != null) s.Connection.Close();
            foreach (var p in unjoined.Values) p.Conn.Close();
            seats.Clear();
            unjoined.Clear();
        }

        // ---------------- Interno ----------------

        Seat FindByConnection(IClientConnection c)
        {
            foreach (var s in seats) if (s.Connection == c) return s;
            return null;
        }

        void HandleMessage(IClientConnection conn, string text, List<RoomEvent> events)
        {
            var msg = MiniJson.TryParseObject(text);
            if (msg == null) return;
            string type = MiniJson.GetString(msg, "t");
            if (type == "join") { Join(conn, MiniJson.GetString(msg, "token"), events); return; }
            if (type == "ping") { conn.Send("{\"t\":\"pong\"}"); return; }

            var seat = FindByConnection(conn);
            if (seat == null || State != RoomState.Playing) return;
            if (type == "paint")
                events.Add(new RoomEvent { Type = RoomEventType.Paint, Seat = seat.Number, X = MiniJson.GetInt(msg, "x", -1), Y = MiniJson.GetInt(msg, "y", -1), Color = MiniJson.GetInt(msg, "c", -1) });
            else if (type == "erase")
                events.Add(new RoomEvent { Type = RoomEventType.Erase, Seat = seat.Number, X = MiniJson.GetInt(msg, "x", -1), Y = MiniJson.GetInt(msg, "y", -1) });
        }

        void Join(IClientConnection conn, string token, List<RoomEvent> events)
        {
            unjoined.Remove(conn.Id);
            if (FindByConnection(conn) != null) return;   // ya tiene asiento

            Seat existing = null;
            if (!string.IsNullOrEmpty(token)) foreach (var s in seats) if (s.Token == token) existing = s;
            if (existing != null)
            {
                if (existing.TimedOut) { Reject(conn, "timeout"); return; }
                var old = existing.Connection;
                existing.Connection = conn;
                existing.Connected = true;
                existing.AwayFor = 0f;
                if (old != null && old != conn) old.Close();
                SendSeat(existing);
                events.Add(new RoomEvent { Type = RoomEventType.Reconnected, Seat = existing.Number });
                return;
            }

            if (State != RoomState.Lobby) { Reject(conn, "started"); return; }
            if (seats.Count >= MaxSeats) { Reject(conn, "full"); return; }

            var seat = new Seat { Number = seats.Count + 1, Token = Guid.NewGuid().ToString("N").Substring(0, 12), Connection = conn, Connected = true };
            seats.Add(seat);
            SendLobbyToAll();
            events.Add(new RoomEvent { Type = RoomEventType.Joined, Seat = seat.Number });
        }

        void Reject(IClientConnection conn, string why)
        {
            conn.Send("{\"t\":\"full\",\"why\":\"" + why + "\"}");
            conn.Close();
        }

        void HandleDisconnect(IClientConnection conn, List<RoomEvent> events)
        {
            unjoined.Remove(conn.Id);
            var seat = FindByConnection(conn);
            if (seat == null) return;
            int number = seat.Number;
            seat.Connection = null;
            seat.Connected = false;
            seat.AwayFor = 0f;
            if (State == RoomState.Lobby)
            {
                seats.Remove(seat);   // en la sala de espera nadie guarda asiento: los demas suben un puesto
                Renumber();
                SendLobbyToAll();
            }
            events.Add(new RoomEvent { Type = RoomEventType.Left, Seat = number });
        }

        void Renumber() { for (int i = 0; i < seats.Count; i++) seats[i].Number = i + 1; }

        void SendLobbyToAll() { foreach (var s in seats) SendSeat(s); }

        void SendSeat(Seat s)
        {
            Send(s, "{\"t\":\"" + (State == RoomState.Lobby ? "lobby" : "started") + "\",\"seat\":" + s.Number.ToString(CultureInfo.InvariantCulture) +
                    ",\"token\":\"" + s.Token + "\",\"count\":" + seats.Count + "}");
        }
    }
}
