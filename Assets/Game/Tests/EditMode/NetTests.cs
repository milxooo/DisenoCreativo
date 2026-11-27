using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using RobaColores.Game.Core;
using RobaColores.Game.Net;

namespace RobaColores.Game.Tests
{
    // Pruebas del modo simultaneo en red: JSON, QR, servidor, sala (asientos, reconexion) y el puente con la partida.
    // Usan un servidor real en localhost y clientes WebSocket del propio .NET (como lo haria un navegador).
    public class NetTests
    {
        // ---------------- JSON ----------------

        [Test]
        public void Json_ParsesObjectsListsAndNumbers()
        {
            var o = MiniJson.TryParseObject("{\"t\":\"paint\",\"x\":3,\"y\":-1,\"c\":2.0,\"list\":[1,2,{\"a\":null}],\"ok\":true,\"s\":\"a\\\"b\\n\"}");
            Assert.IsNotNull(o);
            Assert.AreEqual("paint", MiniJson.GetString(o, "t"));
            Assert.AreEqual(3, MiniJson.GetInt(o, "x", 0));
            Assert.AreEqual(-1, MiniJson.GetInt(o, "y", 0));
            Assert.AreEqual(2, MiniJson.GetInt(o, "c", 0));
            Assert.AreEqual("a\"b\n", MiniJson.GetString(o, "s"));
            Assert.AreEqual(99, MiniJson.GetInt(o, "missing", 99));
        }

        [Test]
        public void Json_RejectsGarbageWithoutThrowing()
        {
            foreach (var bad in new[] { "", "{", "[1,2", "{\"a\":}", "not json", "{\"a\":1}}", "\u0000\u0001" })
                Assert.IsNull(MiniJson.TryParseObject(bad), "Deberia rechazar: " + bad);
            Assert.IsNull(MiniJson.TryParseObject("[1,2,3]"), "Una lista no es un objeto.");
        }

        [Test]
        public void Json_QuoteEscapesAndRoundTrips()
        {
            string text = "linea1\nlinea2 \"comillas\" \\ barra \t tab ñ";
            var o = MiniJson.TryParseObject("{\"v\":" + MiniJson.Quote(text) + "}");
            Assert.AreEqual(text, MiniJson.GetString(o, "v"));
        }

        // ---------------- QR ----------------

        [Test]
        public void Qr_ReedSolomonMatchesTheKnownVector()
        {
            // Ejemplo clasico del estandar (version 1-M, "HELLO WORLD"): 16 palabras de datos -> 10 de correccion.
            var data = new byte[] { 32, 91, 11, 120, 209, 114, 220, 77, 67, 64, 236, 17, 236, 17, 236, 17 };
            var ecc = QrCode.ReedSolomonRemainder(data, QrCode.ReedSolomonDivisor(10));
            CollectionAssert.AreEqual(new byte[] { 196, 35, 39, 119, 235, 215, 231, 226, 93, 23 }, ecc);
        }

        [Test]
        public void Qr_FormatBitsMatchTheStandardTable()
        {
            Assert.AreEqual(Convert.ToInt32("101010000010010", 2), QrCode.FormatBits(true, 0));    // M, mascara 0
            Assert.AreEqual(Convert.ToInt32("111011111000100", 2), QrCode.FormatBits(false, 0));   // L, mascara 0
        }

        [Test]
        public void Qr_HasFindersTimingAndTheExpectedSize()
        {
            var qr = QrCode.Encode("http://192.168.1.50:8765/");
            Assert.AreEqual(qr.Version * 4 + 17, qr.Size);
            Assert.LessOrEqual(qr.Version, 3, "Una URL corta cabe en una version pequena.");
            foreach (var corner in new[] { new[] { 0, 0 }, new[] { qr.Size - 7, 0 }, new[] { 0, qr.Size - 7 } })
            {
                for (int i = 0; i < 7; i++)
                {
                    Assert.IsTrue(qr.GetModule(corner[0] + i, corner[1]), "borde superior del buscador");
                    Assert.IsTrue(qr.GetModule(corner[0] + i, corner[1] + 6), "borde inferior del buscador");
                    Assert.IsTrue(qr.GetModule(corner[0], corner[1] + i), "borde izquierdo del buscador");
                    Assert.IsTrue(qr.GetModule(corner[0] + 6, corner[1] + i), "borde derecho del buscador");
                }
                Assert.IsTrue(qr.GetModule(corner[0] + 3, corner[1] + 3), "centro del buscador");
                Assert.IsFalse(qr.GetModule(corner[0] + 1, corner[1] + 1), "anillo claro del buscador");
            }
            for (int i = 8; i < qr.Size - 8; i++) Assert.AreEqual(i % 2 == 0, qr.GetModule(i, 6), "linea de sincronia horizontal");
            Assert.IsTrue(qr.GetModule(8, qr.Size - 8), "modulo oscuro fijo");
            int dark = 0;
            for (int y = 0; y < qr.Size; y++) for (int x = 0; x < qr.Size; x++) if (qr.GetModule(x, y)) dark++;
            double ratio = dark / (double)(qr.Size * qr.Size);
            Assert.That(ratio, Is.InRange(0.35, 0.65), "Proporcion de modulos oscuros razonable.");
        }

        [Test]
        public void Qr_EncodeUsesBiggerVersionsForLongerTextAndRefusesHugeText()
        {
            Assert.AreEqual(1, QrCode.Encode("abc").Version);
            Assert.Greater(QrCode.Encode(new string('x', 60)).Version, 3);
            Assert.Throws<ArgumentException>(() => QrCode.Encode(new string('x', 500)));
        }

        // ---------------- Servidor y sala ----------------

        sealed class WsClient : IDisposable
        {
            readonly ClientWebSocket socket = new ClientWebSocket();
            public readonly ConcurrentQueue<string> Inbox = new ConcurrentQueue<string>();
            public bool Closed;

            public WsClient(int port)
            {
                Assert.IsTrue(Task.Run(() => socket.ConnectAsync(new Uri("ws://127.0.0.1:" + port + "/ws"), CancellationToken.None)).Wait(5000), "No conecto el WebSocket.");
                Task.Run(ReadLoop);
            }

            async Task ReadLoop()
            {
                var buffer = new byte[16384];
                try
                {
                    while (socket.State == WebSocketState.Open)
                    {
                        var sb = new StringBuilder();
                        WebSocketReceiveResult r;
                        do
                        {
                            r = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), CancellationToken.None).ConfigureAwait(false);
                            if (r.MessageType == WebSocketMessageType.Close) { Closed = true; return; }
                            sb.Append(Encoding.UTF8.GetString(buffer, 0, r.Count));
                        } while (!r.EndOfMessage);
                        Inbox.Enqueue(sb.ToString());
                    }
                }
                catch (Exception) { }
                Closed = true;
            }

            public void Send(string text)
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                Task.Run(() => socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, CancellationToken.None)).Wait(3000);
            }

            public void Drop()
            {
                try { Task.Run(() => socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None)).Wait(2000); } catch (Exception) { }
                Closed = true;
            }

            public void Dispose() { try { socket.Abort(); socket.Dispose(); } catch (Exception) { } }
        }

        LocalWebServer server;
        Room room;
        readonly List<WsClient> clients = new List<WsClient>();
        readonly List<RoomEvent> events = new List<RoomEvent>();

        [SetUp]
        public void SetUp()
        {
            room = new Room();
            server = new LocalWebServer(() => "<html><body>Roba Colores</body></html>");
            room.Attach(server);
            Assert.IsTrue(server.Start(0, 1), "El servidor no pudo abrir un puerto.");
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var c in clients) c.Dispose();
            clients.Clear();
            room.Close();
            server.Dispose();
        }

        WsClient Connect()
        {
            var c = new WsClient(server.Port);
            clients.Add(c);
            return c;
        }

        // Atiende la sala (como lo hace el juego en cada fotograma) hasta que se cumpla la condicion.
        bool Pump(Func<bool> condition, int timeoutMs = 4000, float dt = 0.02f)
        {
            var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < end)
            {
                events.AddRange(room.Update(dt));
                if (condition()) return true;
                Thread.Sleep(5);
            }
            return false;
        }

        // Espera un mensaje de un tipo y lo devuelve ya interpretado (descarta los de otros tipos que lleguen antes).
        Dictionary<string, object> Expect(WsClient c, string type, int timeoutMs = 4000)
        {
            Dictionary<string, object> found = null;
            Pump(() =>
            {
                string text;
                while (c.Inbox.TryDequeue(out text))
                {
                    var o = MiniJson.TryParseObject(text);
                    if (o != null && MiniJson.GetString(o, "t") == type) { found = o; return true; }
                }
                return false;
            }, timeoutMs);
            Assert.IsNotNull(found, "No llego el mensaje '" + type + "'.");
            return found;
        }

        // Deja que lleguen los mensajes pendientes y descarta los que ya no interesan.
        void Drain()
        {
            Pump(() => false, 200);
            foreach (var c in clients) { string t; while (c.Inbox.TryDequeue(out t)) { } }
        }

        WsClient Join(int expectedSeat, string token = null)
        {
            var c = Connect();
            c.Send(token == null ? "{\"t\":\"join\"}" : "{\"t\":\"join\",\"token\":\"" + token + "\"}");
            var reply = Expect(c, "lobby");
            Assert.AreEqual(expectedSeat, MiniJson.GetInt(reply, "seat", -1));
            return c;
        }

        [Test]
        public void Server_ServesThePhonePageOverHttp()
        {
            var request = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + server.Port + "/");
            using (var response = (HttpWebResponse)request.GetResponse())
            using (var reader = new StreamReader(response.GetResponseStream()))
            {
                Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
                StringAssert.Contains("Roba Colores", reader.ReadToEnd());
            }
            var missing = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + server.Port + "/nope");
            var ex = Assert.Throws<WebException>(() => missing.GetResponse());
            Assert.AreEqual(HttpStatusCode.NotFound, ((HttpWebResponse)ex.Response).StatusCode);
        }

        [Test]
        public void Room_AssignsSeatsInArrivalOrder_AndTheFifthPlayerGetsRoomFull()
        {
            for (int seat = 1; seat <= 4; seat++) Join(seat);
            Assert.AreEqual(4, room.ConnectedCount);

            var fifth = Connect();
            fifth.Send("{\"t\":\"join\"}");
            var full = Expect(fifth, "full");
            Assert.AreEqual("full", MiniJson.GetString(full, "why"));
            Assert.AreEqual(4, room.Count, "El quinto no ocupa asiento.");
        }

        [Test]
        public void Room_LobbyDisconnectFreesTheSeatAndLaterPlayersMoveUp()
        {
            var a = Join(1); var b = Join(2); var c = Join(3);
            Drain();
            a.Drop();
            Assert.IsTrue(Pump(() => room.Count == 2), "El asiento del que se fue debe liberarse en la sala de espera.");
            var moved = Expect(b, "lobby");
            Assert.AreEqual(1, MiniJson.GetInt(moved, "seat", -1), "El segundo sube al asiento 1.");
            var movedC = Expect(c, "lobby");
            Assert.AreEqual(2, MiniJson.GetInt(movedC, "seat", -1));
        }

        [Test]
        public void Room_AfterStartNobodyNewCanJoin()
        {
            Join(1); Join(2);
            room.Start();
            var late = Connect();
            late.Send("{\"t\":\"join\"}");
            var rej = Expect(late, "full");
            Assert.AreEqual("started", MiniJson.GetString(rej, "why"));
        }

        [Test]
        public void Room_ReconnectWithTheTokenKeepsTheSeat()
        {
            var a = Connect();
            a.Send("{\"t\":\"join\"}");
            var lobby = Expect(a, "lobby");
            string token = MiniJson.GetString(lobby, "token");
            Join(2);
            room.Start();
            Expect(a, "started");

            a.Drop();
            Assert.IsTrue(Pump(() => events.Exists(e => e.Type == RoomEventType.Left && e.Seat == 1)), "Debe avisar que el asiento 1 se desconecto.");
            var again = Connect();
            again.Send("{\"t\":\"join\",\"token\":\"" + token + "\"}");
            var back = Expect(again, "started");
            Assert.AreEqual(1, MiniJson.GetInt(back, "seat", -1), "Vuelve a su asiento.");
            Assert.IsTrue(events.Exists(e => e.Type == RoomEventType.Reconnected && e.Seat == 1));
            Assert.IsFalse(events.Exists(e => e.Type == RoomEventType.TimedOut));
        }

        [Test]
        public void Room_SeatTimesOutAfterTheGracePeriod_AndCannotComeBack()
        {
            room.GraceSeconds = 1f;
            var a = Connect();
            a.Send("{\"t\":\"join\"}");
            string token = MiniJson.GetString(Expect(a, "lobby"), "token");
            Join(2);
            room.Start();
            a.Drop();
            Assert.IsTrue(Pump(() => events.Exists(e => e.Type == RoomEventType.Left)));
            Assert.IsTrue(Pump(() => events.Exists(e => e.Type == RoomEventType.TimedOut && e.Seat == 1), 4000, 0.25f), "Debe vencer el plazo.");

            var late = Connect();
            late.Send("{\"t\":\"join\",\"token\":\"" + token + "\"}");
            var rej = Expect(late, "full");
            Assert.AreEqual("timeout", MiniJson.GetString(rej, "why"));
        }

        [Test]
        public void Room_IgnoresGarbageAndPaintsBeforeTheGameStarts()
        {
            var a = Join(1);
            a.Send("esto no es json");
            a.Send("{\"t\":\"paint\",\"x\":0,\"y\":0,\"c\":0}");   // antes de empezar no cuenta
            a.Send("{\"t\":\"ping\"}");
            Expect(a, "pong");
            Assert.IsFalse(events.Exists(e => e.Type == RoomEventType.Paint));
            Assert.AreEqual(1, room.ConnectedCount, "Los mensajes basura no deben tumbar la conexion.");
        }

        // ---------------- Puente con la partida ----------------

        [Test]
        public void Bridge_TheHostDecidesWhoCompletesTheFigureFirst()
        {
            var phones = new[] { Join(1), Join(2), Join(3) };
            room.Start();
            foreach (var p in phones) Expect(p, "started");

            // J0=6, J1=3, J2=1 -> empieza el asiento 1; cara 0 del dado (avanza 1); figura 0 (la de prueba, 2x2).
            var cfg = new GameConfig { Mode = GameMode.Simultaneo, MinPlayers = 2, MaxPlayers = 4 };
            var session = new GameSession(cfg, SmallLine(), Fixtures.Catalog(), new QueueRandom(6, 3, 1, 0, 0));
            for (int i = 0; i < 3; i++) session.AddPlayer("J" + i, i);
            session.StartGame();
            session.RollMoveDie();
            var bridge = new RoundBridge(room, session, new[] { "#D8363A", "#F08A24", "#F2D335", "#3FAE4A", "#3C78D8", "#8E4FBF", "#2B2B33", "#F4EFE0" });
            bridge.BeginRound();

            var round1 = Expect(phones[0], "round");
            Assert.AreEqual(2, MiniJson.GetInt(round1, "w", 0));
            Assert.AreEqual(2, MiniJson.GetInt(round1, "h", 0));
            Assert.AreEqual(8, ((List<object>)round1["palette"]).Count);
            Assert.AreEqual(200, (int)(double)((List<object>)round1["units"])[0]);

            // El telefono 3 pinta la figura entera (celdas: [0 1 / 1 vacio]); el 2 tarda mas.
            phones[2].Send("{\"t\":\"paint\",\"x\":0,\"y\":0,\"c\":0}");
            phones[2].Send("{\"t\":\"paint\",\"x\":1,\"y\":0,\"c\":1}");
            phones[1].Send("{\"t\":\"paint\",\"x\":0,\"y\":0,\"c\":0}");
            phones[2].Send("{\"t\":\"paint\",\"x\":0,\"y\":1,\"c\":1}");
            Assert.IsTrue(Pump(() => { var ev = new List<RoomEvent>(events); events.Clear(); bridge.Handle(ev); return session.Round.Finished; }), "La ronda debe terminar cuando el asiento 3 completa la figura.");
            session.Tick(0.01f);

            Assert.AreEqual(FinishReason.Completed, session.Round.Reason);
            CollectionAssert.AreEqual(new[] { 2 }, new List<int>(session.RoundWinners), "Gana el jugador 3 (asiento 3), aunque otro pinto antes una celda.");

            var ack = Expect(phones[2], "cell");
            Assert.AreEqual("", MiniJson.GetString(ack, "why"));
            bridge.EndRound();
            var end3 = Expect(phones[2], "end");
            Assert.AreEqual(3, MiniJson.GetInt(end3, "winner", 0));
            Assert.AreEqual(true, end3["you"]);
            var end1 = Expect(phones[0], "end");
            Assert.AreEqual(false, end1["you"]);

            // Despues del fin, un pixel tardio se rechaza y se contesta con el estado real.
            phones[1].Send("{\"t\":\"paint\",\"x\":1,\"y\":0,\"c\":1}");
            Pump(() => { var ev = new List<RoomEvent>(events); events.Clear(); bridge.Handle(ev); return false; }, 300);
            Assert.AreEqual(-1, session.Round == null ? -1 : session.Round.GridOf(1).Get(1, 0), "El pixel tardio no se pinta.");
        }

        [Test]
        public void Bridge_RejectsPaintsWithoutUnitsAndResendsTheRoundOnReconnect()
        {
            var a = Connect();
            a.Send("{\"t\":\"join\"}");
            string token = MiniJson.GetString(Expect(a, "lobby"), "token");
            var b = Join(2);
            room.Start();
            Expect(a, "started"); Expect(b, "started");

            var cfg = new GameConfig { Mode = GameMode.Simultaneo, MinPlayers = 2, MaxPlayers = 4, InitialUnitsPerColor = 1 };
            var session = new GameSession(cfg, SmallLine(), Fixtures.Catalog(), new QueueRandom(6, 1, 0, 0));
            session.AddPlayer("J0", 0); session.AddPlayer("J1", 1);
            session.StartGame();
            session.RollMoveDie();
            var bridge = new RoundBridge(room, session, new[] { "#D8363A", "#F08A24", "#F2D335", "#3FAE4A", "#3C78D8", "#8E4FBF", "#2B2B33", "#F4EFE0" });
            bridge.BeginRound();
            Expect(a, "round");

            a.Send("{\"t\":\"paint\",\"x\":0,\"y\":0,\"c\":0}");   // gasta la unica unidad roja
            a.Send("{\"t\":\"paint\",\"x\":1,\"y\":0,\"c\":0}");   // ya no hay
            int handled = 0;
            Assert.IsTrue(Pump(() => { var ev = new List<RoomEvent>(events); events.Clear(); bridge.Handle(ev); handled += ev.Count; return handled >= 2; }));
            Expect(a, "cell");
            var second = Expect(a, "cell");
            Assert.AreEqual("units", MiniJson.GetString(second, "why"));
            Assert.AreEqual(-1, MiniJson.GetInt(second, "c", 99), "La celda sigue vacia.");

            // El telefono 1 se cae y vuelve: recibe la ronda con lo que ya habia pintado.
            a.Drop();
            Pump(() => events.Exists(e => e.Type == RoomEventType.Left), 2000);
            events.Clear();
            var again = Connect();
            again.Send("{\"t\":\"join\",\"token\":\"" + token + "\"}");
            Assert.IsTrue(Pump(() => { var ev = new List<RoomEvent>(events); events.Clear(); bridge.Handle(ev); return ev.Exists(e => e.Type == RoomEventType.Reconnected); }));
            var resend = Expect(again, "round");
            var cells = (List<object>)resend["cells"];
            Assert.AreEqual(0, (int)(double)cells[0], "La celda (0,0) conserva el rojo.");
        }

        static BoardGraph SmallLine()
        {
            var b = new BoardGraph();
            b.Add(new BoardTile { Id = 0, Name = "S", Color = TileColor.Rojo, IsStart = true });
            b.Add(new BoardTile { Id = 1, Name = "T1", Color = TileColor.Rojo });
            b.Add(new BoardTile { Id = 2, Name = "T2", Color = TileColor.Verde });
            b.Add(new BoardTile { Id = 3, Name = "M", Color = TileColor.Negro, IsFinish = true });
            b.Connect(0, 1); b.Connect(1, 2); b.Connect(2, 3);
            return b;
        }
    }
}
