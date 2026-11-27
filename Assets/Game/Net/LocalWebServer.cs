using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace RobaColores.Game.Net
{
    // Una conexion de telefono. Enviar es seguro desde cualquier hilo.
    public interface IClientConnection
    {
        int Id { get; }
        bool IsOpen { get; }
        void Send(string text);
        void Close();
    }

    // Servidor HTTP + WebSocket minimo, sin dependencias: sirve la pagina del telefono en "/" y acepta WebSockets en "/ws".
    // Los eventos se disparan desde hilos de red: quien los recibe solo debe encolar (ver Room).
    public sealed class LocalWebServer : IDisposable
    {
        public const string WebSocketPath = "/ws";
        const string Guid13 = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11";
        const int MaxPayload = 16 * 1024;
        const int MaxConnections = 24;

        readonly Func<string> pageProvider;
        readonly List<WsConnection> connections = new List<WsConnection>();
        TcpListener listener;
        Thread acceptThread, keepAliveThread;
        volatile bool running;
        int nextId;

        public event Action<IClientConnection> Connected;
        public event Action<IClientConnection, string> Message;
        public event Action<IClientConnection> Disconnected;

        public int Port { get; private set; }
        public bool IsRunning { get { return running; } }

        public LocalWebServer(Func<string> pageProvider) { this.pageProvider = pageProvider; }

        // Escucha en el primer puerto libre desde "preferred". Devuelve false si no pudo abrir ninguno.
        public bool Start(int preferred, int attempts)
        {
            for (int i = 0; i < attempts; i++)
            {
                int port = preferred == 0 ? 0 : preferred + i;
                try
                {
                    var l = new TcpListener(IPAddress.Any, port);
                    l.Start(16);
                    listener = l;
                    Port = ((IPEndPoint)l.LocalEndpoint).Port;
                    break;
                }
                catch (SocketException) { if (preferred == 0) return false; }
            }
            if (listener == null) return false;
            running = true;
            acceptThread = new Thread(AcceptLoop) { IsBackground = true, Name = "RobaColores-Accept" };
            acceptThread.Start();
            keepAliveThread = new Thread(KeepAliveLoop) { IsBackground = true, Name = "RobaColores-KeepAlive" };
            keepAliveThread.Start();
            return true;
        }

        public void Dispose()
        {
            running = false;
            try { if (listener != null) listener.Stop(); } catch (Exception) { }
            WsConnection[] all;
            lock (connections) { all = connections.ToArray(); connections.Clear(); }
            foreach (var c in all) c.Close();
            listener = null;
        }

        void AcceptLoop()
        {
            while (running)
            {
                TcpClient client;
                try { client = listener.AcceptTcpClient(); }
                catch (Exception) { return; }   // el listener se cerro
                var t = new Thread(() => Serve(client)) { IsBackground = true, Name = "RobaColores-Client" };
                t.Start();
            }
        }

        // Cada 5 s manda un ping; una conexion que no responde nada en 20 s se cierra (telefono apagado o sin red).
        void KeepAliveLoop()
        {
            while (running)
            {
                Thread.Sleep(2500);
                WsConnection[] all;
                lock (connections) all = connections.ToArray();
                var now = DateTime.UtcNow;
                foreach (var c in all)
                {
                    if ((now - c.LastReceive).TotalSeconds > 20) { c.Close(); continue; }
                    if ((now - c.LastPing).TotalSeconds >= 5) c.SendPing();
                }
            }
        }

        void Serve(TcpClient client)
        {
            WsConnection ws = null;
            try
            {
                client.NoDelay = true;
                var stream = client.GetStream();
                stream.ReadTimeout = 8000;   // solo para la cabecera HTTP; luego se quita
                var request = ReadHttpRequest(stream);
                if (request == null) { client.Close(); return; }

                string upgrade;
                request.Headers.TryGetValue("upgrade", out upgrade);
                if (upgrade != null && upgrade.ToLowerInvariant().Contains("websocket") && request.Path.StartsWith(WebSocketPath))
                {
                    string key;
                    if (!request.Headers.TryGetValue("sec-websocket-key", out key)) { WriteHttp(stream, 400, "text/plain", "Falta Sec-WebSocket-Key"); client.Close(); return; }
                    lock (connections)
                    {
                        if (connections.Count >= MaxConnections) { WriteHttp(stream, 503, "text/plain", "Servidor lleno"); client.Close(); return; }
                    }
                    string accept = Convert.ToBase64String(SHA1.Create().ComputeHash(Encoding.ASCII.GetBytes(key.Trim() + Guid13)));
                    var head = "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + accept + "\r\n\r\n";
                    var bytes = Encoding.ASCII.GetBytes(head);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.ReadTimeout = Timeout.Infinite;

                    ws = new WsConnection(Interlocked.Increment(ref nextId), client, stream);
                    lock (connections) connections.Add(ws);
                    Raise(() => { if (Connected != null) Connected(ws); });
                    ReadFrames(ws);
                    return;
                }

                if (request.Method == "GET" && (request.Path == "/" || request.Path.StartsWith("/?") || request.Path == "/index.html"))
                    WriteHttp(stream, 200, "text/html; charset=utf-8", pageProvider());
                else if (request.Path == "/favicon.ico")
                    WriteHttp(stream, 204, "text/plain", "");
                else
                    WriteHttp(stream, 404, "text/plain", "No encontrado");
                client.Close();
            }
            catch (Exception) { /* conexion rota: se limpia abajo */ }
            finally
            {
                if (ws != null)
                {
                    lock (connections) connections.Remove(ws);
                    ws.MarkClosed();
                    ws.Dispose();
                    var gone = ws;
                    Raise(() => { if (Disconnected != null) Disconnected(gone); });   // una sola vez por conexion
                }
                else { try { client.Close(); } catch (Exception) { } }
            }
        }

        static void Raise(Action a)
        {
            try { a(); } catch (Exception) { /* un error del receptor no debe tumbar el hilo de red */ }
        }

        // ---------------- HTTP ----------------

        sealed class HttpRequest
        {
            public string Method, Path;
            public Dictionary<string, string> Headers = new Dictionary<string, string>();
        }

        static HttpRequest ReadHttpRequest(NetworkStream stream)
        {
            var buffer = new byte[8192];
            int length = 0;
            while (length < buffer.Length)
            {
                int n = stream.Read(buffer, length, buffer.Length - length);
                if (n <= 0) return null;
                length += n;
                if (HasHeaderEnd(buffer, length)) break;
            }
            if (!HasHeaderEnd(buffer, length)) return null;
            var lines = Encoding.ASCII.GetString(buffer, 0, length).Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' ');
            if (first.Length < 2) return null;
            var req = new HttpRequest { Method = first[0], Path = first[1] };
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon > 0) req.Headers[lines[i].Substring(0, colon).Trim().ToLowerInvariant()] = lines[i].Substring(colon + 1).Trim();
            }
            return req;
        }

        static bool HasHeaderEnd(byte[] b, int length)
        {
            for (int i = 3; i < length; i++)
                if (b[i - 3] == '\r' && b[i - 2] == '\n' && b[i - 1] == '\r' && b[i] == '\n') return true;
            return false;
        }

        static void WriteHttp(NetworkStream stream, int status, string contentType, string body)
        {
            var payload = Encoding.UTF8.GetBytes(body ?? "");
            string reason = status == 200 ? "OK" : status == 204 ? "No Content" : status == 400 ? "Bad Request" : status == 404 ? "Not Found" : "Service Unavailable";
            var head = "HTTP/1.1 " + status + " " + reason + "\r\nContent-Type: " + contentType + "\r\nContent-Length: " + payload.Length +
                       "\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n";
            var h = Encoding.ASCII.GetBytes(head);
            stream.Write(h, 0, h.Length);
            if (payload.Length > 0) stream.Write(payload, 0, payload.Length);
        }

        // ---------------- WebSocket ----------------

        void ReadFrames(WsConnection ws)
        {
            var message = new MemoryStream();
            while (running && ws.IsOpen)
            {
                int b0 = ws.ReadByte(), b1 = ws.ReadByte();
                if (b0 < 0 || b1 < 0) return;
                ws.LastReceive = DateTime.UtcNow;
                bool fin = (b0 & 0x80) != 0;
                int opcode = b0 & 0x0F;
                bool masked = (b1 & 0x80) != 0;
                long len = b1 & 0x7F;
                if (len == 126) { var e = ws.ReadExactly(2); if (e == null) return; len = (e[0] << 8) | e[1]; }
                else if (len == 127)
                {
                    var e = ws.ReadExactly(8); if (e == null) return;
                    len = 0; for (int i = 0; i < 8; i++) len = (len << 8) | e[i];
                }
                if (!masked || len > MaxPayload) { ws.Close(); return; }   // un cliente real siempre enmascara; y no se admiten mensajes grandes
                var mask = ws.ReadExactly(4); if (mask == null) return;
                var payload = ws.ReadExactly((int)len); if (payload == null) return;
                for (int i = 0; i < payload.Length; i++) payload[i] ^= mask[i % 4];

                if (opcode == 0x8) { ws.Close(); return; }                       // cerrar
                if (opcode == 0x9) { ws.SendFrame(0xA, payload); continue; }     // ping -> pong
                if (opcode == 0xA) continue;                                     // pong
                if (opcode == 0x1 || opcode == 0x0)                              // texto o continuacion
                {
                    if (message.Length + payload.Length > MaxPayload) { ws.Close(); return; }
                    message.Write(payload, 0, payload.Length);
                    if (fin)
                    {
                        string text = Encoding.UTF8.GetString(message.ToArray());
                        message.SetLength(0);
                        var conn = ws;
                        Raise(() => { if (Message != null) Message(conn, text); });
                    }
                }
                // los mensajes binarios y otros codigos se ignoran
            }
        }

        // Una conexion WebSocket ya establecida.
        sealed class WsConnection : IClientConnection, IDisposable
        {
            readonly TcpClient client;
            readonly NetworkStream stream;
            readonly object writeLock = new object();
            int closed;

            public int Id { get; private set; }
            public DateTime LastReceive = DateTime.UtcNow;
            public DateTime LastPing = DateTime.UtcNow;
            public bool IsOpen { get { return Thread.VolatileRead(ref closed) == 0; } }

            public WsConnection(int id, TcpClient client, NetworkStream stream) { Id = id; this.client = client; this.stream = stream; }

            public int ReadByte()
            {
                try { return stream.ReadByte(); } catch (Exception) { return -1; }
            }

            public byte[] ReadExactly(int count)
            {
                var buf = new byte[count];
                int got = 0;
                try
                {
                    while (got < count)
                    {
                        int n = stream.Read(buf, got, count - got);
                        if (n <= 0) return null;
                        got += n;
                    }
                }
                catch (Exception) { return null; }
                return buf;
            }

            public void Send(string text) { SendFrame(0x1, Encoding.UTF8.GetBytes(text)); }

            public void SendPing() { LastPing = DateTime.UtcNow; SendFrame(0x9, new byte[0]); }

            public void SendFrame(int opcode, byte[] payload)
            {
                if (!IsOpen) return;
                try
                {
                    var header = new List<byte> { (byte)(0x80 | opcode) };
                    if (payload.Length < 126) header.Add((byte)payload.Length);
                    else if (payload.Length <= 0xFFFF) { header.Add(126); header.Add((byte)(payload.Length >> 8)); header.Add((byte)payload.Length); }
                    else
                    {
                        header.Add(127);
                        for (int i = 7; i >= 0; i--) header.Add((byte)((long)payload.Length >> (8 * i)));
                    }
                    lock (writeLock)
                    {
                        stream.Write(header.ToArray(), 0, header.Count);
                        if (payload.Length > 0) stream.Write(payload, 0, payload.Length);
                    }
                }
                catch (Exception) { Close(); }
            }

            public bool MarkClosed() { return Interlocked.Exchange(ref closed, 1) == 0; }

            public void Close()
            {
                if (!MarkClosed()) return;
                try { SendCloseFrame(); } catch (Exception) { }
                try { client.Close(); } catch (Exception) { }   // desbloquea la lectura del hilo de red
            }

            void SendCloseFrame()
            {
                lock (writeLock) { stream.Write(new byte[] { 0x88, 0x00 }, 0, 2); }
            }

            public void Dispose() { try { client.Close(); } catch (Exception) { } }
        }
    }
}
