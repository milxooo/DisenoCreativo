using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Text;
using System.Threading;
using RobaColores.Game.Core;
using RobaColores.Game.Presentation;
using UnityEngine;

namespace RobaColores.Game.Network
{
    // Servidor HTTP embebido en Unity. Los clientes son moviles en la misma WiFi.
    // El hilo del servidor solo parsea HTTP y encola acciones; el nucleo se toca siempre en Update().
    public sealed class PhoneSessionServer : MonoBehaviour
    {
        const int MaxGuests = 4;
        const int MaxRequestBytes = 64 * 1024;
        const int MaxBodyBytes = 16 * 1024;
        const int MainActionTimeoutMs = 1000;
        const int DisconnectSeconds = 15;   // sin sondeo /state durante este tiempo = desconectado

        static PhoneSessionServer instance;
        public static PhoneSessionServer Instance { get { return instance; } }

        readonly object guestLock = new object();
        readonly List<Guest> guests = new List<Guest>();

        readonly object waitLock = new object();
        readonly List<ManualResetEventSlim> waits = new List<ManualResetEventSlim>();

        readonly ConcurrentQueue<Action> pending = new ConcurrentQueue<Action>();

        readonly object paletteLock = new object();
        readonly List<string> paletteColors = new List<string>(new string[]
        {
            "#D8363A", "#F08A24", "#F2D335", "#3FAE4A", "#3C78D8", "#8E4FBF", "#2B2B33", "#F4EFE0"
        });
        readonly List<string> paletteNames = new List<string>(new string[]
        {
            "Rojo", "Naranja", "Amarillo", "Verde", "Azul", "Morado", "Negro", "Blanco"
        });

        TcpListener listener;
        Thread acceptThread;
        volatile bool running;
        int requestedPort = -1;

        // Solo se lee/escribe en el hilo principal (Update, Attach, Detach o acciones encoladas).
        GameSession session;
        bool hasSeenRound; // para saber si un "waiting" posterior es realmente un final de reto
        bool matchAbandoned;
        string matchMap = "Isla pirata";
        string matchMode = "Simultáneo";

        // Datos de la partida que el móvil necesita para mostrarla completa.
        public struct GridSnapshot
        {
            public int PlayerId;
            public int[] Cells;
            public bool Done;
            public bool Online;
        }

        public bool IsRunning { get { return running && listener != null; } }
        public string Url { get; private set; }
        public int Port { get; private set; } = 8787;

        public int JoinedCount { get { lock (guestLock) return guests.Count; } }

        public IReadOnlyList<string> GuestNames
        {
            get
            {
                lock (guestLock)
                {
                    List<string> result = new List<string>();
                    for (int i = 0; i < guests.Count; i++) result.Add(guests[i].Name);
                    return result.AsReadOnly();
                }
            }
        }

        public IReadOnlyList<int> GuestCharacters
        {
            get
            {
                lock (guestLock)
                {
                    List<int> result = new List<int>();
                    for (int i = 0; i < guests.Count; i++) result.Add(guests[i].CharacterId);
                    return result.AsReadOnly();
                }
            }
        }

        public event Action GuestJoined;
        public event Action<MoveFace> RemoteRoll;
        public event Action RemotePath;
        public event Action<int> RemoteFinish;

        sealed class Guest
        {
            public int Id;
            public string Name;
            public int CharacterId;
            public string Token;
            public DateTime LastSeenUtc;
            public bool Left;   // salió a propósito: conserva su puesto para poder volver

            public Guest(int id, string name, int characterId, string token)
            {
                Id = id; Name = name; CharacterId = characterId; Token = token;
                LastSeenUtc = DateTime.UtcNow;
            }

            public bool Online { get { return !Left && (DateTime.UtcNow - LastSeenUtc).TotalSeconds < DisconnectSeconds; } }
        }

        // ---------- ciclo de vida Unity ----------

        void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
            DontDestroyOnLoad(gameObject);
            Url = "";
        }

        void OnDestroy()
        {
            if (instance == this)
            {
                StopServer();
                instance = null;
            }
        }

        void Update()
        {
            // Ejecutar en el hilo principal todo lo que toca el nucleo.
            Action action;
            while (pending.TryDequeue(out action))
            {
                try { action(); }
                catch (Exception ex) { Debug.LogWarning("[PhoneSessionServer] Acción diferida: " + ex.Message); }
            }

            // Reintento suave si el listener cayo (sin bloquear el hilo principal).
            if (requestedPort > 0 && !IsRunning && Time.frameCount % 120 == 0)
            {
                int port = requestedPort;
                StartServer(port);
            }
        }

        // ---------- API publica ----------

        public bool StartServer(int port = 8787)
        {
            StopServer();
            try
            {
                TcpListener tcp = new TcpListener(IPAddress.Any, port);
                tcp.Start();
                listener = tcp;
                Port = port;
                Url = "http://" + DetectLanIp() + ":" + port + "/";
                running = true;
                requestedPort = port;

                acceptThread = new Thread(AcceptLoop);
                acceptThread.IsBackground = true;
                acceptThread.Name = "PhoneSessionServer";
                acceptThread.Start();
                return true;
            }
            catch (Exception ex)
            {
                running = false;
                listener = null;
                Url = "";
                Debug.LogWarning("[PhoneSessionServer] No se pudo abrir el puerto " + port + ": " + ex.Message);
                return false;
            }
        }

        public void StopServer()
        {
            running = false;
            requestedPort = -1;

            TcpListener tcp = listener;
            listener = null;
            if (tcp != null)
            {
                try { tcp.Stop(); }
                catch (Exception) { }
            }
            acceptThread = null;

            // Despierta cualquier peticion esperando al hilo principal.
            lock (waitLock)
            {
                for (int i = 0; i < waits.Count; i++)
                {
                    try { waits[i].Set(); }
                    catch (Exception) { }
                }
                waits.Clear();
            }
            Url = "";
        }

        public void Attach(GameSession newSession)
        {
            session = newSession;
            hasSeenRound = false;
            matchAbandoned = false;
            if (session != null) SyncGuestsIntoSession();
        }

        public void Detach()
        {
            session = null;
        }

        // El botón SALIR del PC cierra la partida también en los móviles.
        public void AbortFromHost()
        {
            GameSession s = session;
            if (s == null || s.Phase == GamePhase.GameOver) return;
            s.Abort();
            matchAbandoned = true;
            Action handler = GuestJoined;
            if (handler != null) handler();
        }

        public void ClearGuests()
        {
            lock (guestLock) guests.Clear();
            hasSeenRound = false;
            matchAbandoned = false;
        }

        // Paleta opcional; si no se llama se usan los 8 colores por defecto del juego.
        public void SetPalette(IList<string> hexColors, IList<string> names)
        {
            if (hexColors == null || hexColors.Count == 0) return;
            lock (paletteLock)
            {
                paletteColors.Clear();
                paletteNames.Clear();
                for (int i = 0; i < hexColors.Count; i++)
                    paletteColors.Add(string.IsNullOrEmpty(hexColors[i]) ? "#FFFFFF" : hexColors[i]);
                for (int i = 0; i < hexColors.Count; i++)
                    paletteNames.Add(names != null && i < names.Count && !string.IsNullOrEmpty(names[i]) ? names[i] : "Color " + (i + 1));
            }
        }

        // La pantalla grande y el móvil muestran el mismo nombre de mapa y de modo.
        public void SetMatchInfo(string map, string mode)
        {
            matchMap = string.IsNullOrEmpty(map) ? "Isla pirata" : map;
            matchMode = string.IsNullOrEmpty(mode) ? "Simultáneo" : mode;
        }

        // Llamado desde MinigameView en el hilo principal: espejo de lo que pintan los móviles.
        public IReadOnlyList<GridSnapshot> SnapshotMinigame()
        {
            GameSession s = session;
            if (s == null || s.Round == null || s.Phase != GamePhase.MinigameRunning) return null;
            var result = new List<GridSnapshot>();
            foreach (int id in s.Round.ParticipantIds)
            {
                var grid = s.Round.GridOf(id);
                if (grid == null) continue;
                result.Add(new GridSnapshot
                {
                    PlayerId = id,
                    Cells = grid.Snapshot(),
                    Done = s.Round.IsPlayerDone(id),
                    Online = IsGuestOnline(id)
                });
            }
            return result;
        }

        // ---------- sincronizacion con el nucleo (siempre en hilo principal) ----------

        void SyncGuestsIntoSession()
        {
            if (session == null || session.Phase != GamePhase.Setup) return;
            Guest[] snapshot;
            lock (guestLock) snapshot = guests.ToArray();

            for (int i = 0; i < snapshot.Length; i++)
            {
                Guest g = snapshot[i];
                if (session.Players.Count > g.Id) continue; // ya estaba (host u otra fuente)
                if (session.Players.Count == g.Id) TryAddPlayer(g);
                else Debug.LogWarning("[PhoneSessionServer] Id de invitado fuera de orden: " + g.Id);
            }
        }

        void TryAddPlayer(Guest g)
        {
            if (session == null || session.Phase != GamePhase.Setup) return;
            try { session.AddPlayer(g.Name, g.CharacterId); }
            catch (Exception ex) { Debug.LogWarning("[PhoneSessionServer] No se añadió " + g.Name + ": " + ex.Message); }
        }

        void PostToMain(Action action)
        {
            pending.Enqueue(delegate()
            {
                try { action(); }
                catch (Exception ex) { Debug.LogWarning("[PhoneSessionServer] " + ex.Message); }
            });
        }

        // Ejecuta work() en Update() y espera como maximo 1 s para poder responder al movil.
        string RunOnMain(Func<string> work, string fallback)
        {
            string result = fallback;
            ManualResetEventSlim evt = new ManualResetEventSlim(false); // no se dispose: la accion puede terminar tarde
            lock (waitLock) waits.Add(evt);

            pending.Enqueue(delegate()
            {
                try { result = work(); }
                catch (Exception ex) { result = ErrorJson("Error interno del servidor: " + ex.Message); }
                finally { evt.Set(); }
            });

            evt.Wait(MainActionTimeoutMs);
            lock (waitLock) waits.Remove(evt);
            return result;
        }

        // ---------- aceptacion y HTTP ----------

        void AcceptLoop()
        {
            TcpListener local = listener;
            while (running && local != null)
            {
                TcpClient client = null;
                try
                {
                    client = local.AcceptTcpClient();
                }
                catch (SocketException) { break; }
                catch (ObjectDisposedException) { break; }
                catch (Exception) { break; }

                TcpClient accepted = client;
                ThreadPool.QueueUserWorkItem(delegate(object state) { HandleClient((TcpClient)state); }, accepted);
            }
        }

        void HandleClient(TcpClient client)
        {
            try
            {
                client.ReceiveTimeout = 5000;
                client.SendTimeout = 5000;
                NetworkStream stream = client.GetStream();

                string method, path, body;
                if (!TryReadRequest(stream, out method, out path, out body)) return;

                int queryAt = path.IndexOf('?');
                string route = queryAt >= 0 ? path.Substring(0, queryAt) : path;
                string query = queryAt >= 0 ? path.Substring(queryAt + 1) : "";

                if (method == "OPTIONS")
                {
                    SendResponse(stream, 204, "text/plain; charset=utf-8", "");
                    return;
                }
                if (method == "GET" && route == "/")
                {
                    SendResponse(stream, 200, "text/html; charset=utf-8", PhoneWebClient.Html);
                    return;
                }
                if (method == "GET" && route == "/state")
                {
                    SendJson(stream, 200, StateJson(ParseQuery(query, "id")));
                    return;
                }
                if (method == "POST" && route == "/join")
                {
                    HandleJoin(stream, body);
                    return;
                }
                if (method == "POST" && route == "/paint")
                {
                    int id, x, y, color;
                    if (!ReadIds(body, out id, out x, out y, out color))
                    {
                        SendJson(stream, 400, ErrorJson("Faltan id, x, y o color."));
                        return;
                    }
                    string timeout = ErrorJson("El servidor está ocupado, inténtalo otra vez.");
                    SendJson(stream, 200, RunOnMain(delegate() { return PaintCore(id, x, y, color); }, timeout));
                    return;
                }
                if (method == "POST" && route == "/erase")
                {
                    int id, x, y, color;
                    if (!ReadIds(body, out id, out x, out y, out color))
                    {
                        SendJson(stream, 400, ErrorJson("Faltan id, x o y."));
                        return;
                    }
                    string timeout = ErrorJson("El servidor está ocupado, inténtalo otra vez.");
                    SendJson(stream, 200, RunOnMain(delegate() { return EraseCore(id, x, y); }, timeout));
                    return;
                }
                if (method == "POST" && route == "/finish")
                {
                    int id;
                    if (!TryGetJsonInt(body, "id", out id))
                    {
                        SendJson(stream, 400, ErrorJson("Falta el id del jugador."));
                        return;
                    }
                    string timeout = ErrorJson("El servidor está ocupado, inténtalo otra vez.");
                    SendJson(stream, 200, RunOnMain(delegate() { return FinishCore(id); }, timeout));
                    return;
                }
                if (method == "POST" && route == "/roll")
                {
                    int id;
                    if (!TryGetJsonInt(body, "id", out id))
                    {
                        SendJson(stream, 400, ErrorJson("Falta el id del jugador."));
                        return;
                    }
                    string timeout = ErrorJson("El servidor está ocupado, inténtalo otra vez.");
                    SendJson(stream, 200, RunOnMain(delegate() { return RollCore(id); }, timeout));
                    return;
                }
                if (method == "POST" && route == "/choose")
                {
                    int id, tile;
                    if (!TryGetJsonInt(body, "id", out id) || !TryGetJsonInt(body, "tile", out tile))
                    {
                        SendJson(stream, 400, ErrorJson("Faltan id o camino."));
                        return;
                    }
                    string timeout = ErrorJson("El servidor está ocupado, inténtalo otra vez.");
                    SendJson(stream, 200, RunOnMain(delegate() { return ChooseCore(id, tile); }, timeout));
                    return;
                }
                if (method == "POST" && route == "/leave")
                {
                    int id;
                    if (!TryGetJsonInt(body, "id", out id))
                    {
                        SendJson(stream, 400, ErrorJson("Falta el id del jugador."));
                        return;
                    }
                    string timeout = ErrorJson("El servidor está ocupado, inténtalo otra vez.");
                    SendJson(stream, 200, RunOnMain(delegate() { return LeaveCore(id); }, timeout));
                    return;
                }
                if (method == "POST" && route == "/rejoin")
                {
                    string token;
                    if (!TryGetJsonString(body, "token", out token) || string.IsNullOrEmpty(token))
                    {
                        SendJson(stream, 400, ErrorJson("Falta el token de reconexión."));
                        return;
                    }
                    Guest g = FindGuestByToken(token);
                    if (g == null)
                    {
                        SendJson(stream, 200, ErrorJson("No encontramos tu puesto. Vuelve a unirte."));
                        return;
                    }
                    TouchGuest(g.Id);
                    SendJson(stream, 200, GuestJson(g));
                    return;
                }
                if (method == "POST" && route == "/abandon")
                {
                    int id;
                    if (!TryGetJsonInt(body, "id", out id))
                    {
                        SendJson(stream, 400, ErrorJson("Falta el id del jugador."));
                        return;
                    }
                    string timeout = ErrorJson("El servidor está ocupado, inténtalo otra vez.");
                    SendJson(stream, 200, RunOnMain(delegate() { return AbandonCore(id); }, timeout));
                    return;
                }

                SendJson(stream, 404, ErrorJson("Ruta no encontrada."));
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[PhoneSessionServer] Cliente HTTP: " + ex.Message);
            }
            finally
            {
                try { client.Close(); }
                catch (Exception) { }
            }
        }

        void HandleJoin(NetworkStream stream, string body)
        {
            // Reunirse con el mismo token recupera el puesto (incluso a mitad de partida).
            string token;
            if (!TryGetJsonString(body, "token", out token)) token = "";
            Guest existing = FindGuestByToken(token);
            if (existing != null)
            {
                TouchGuest(existing.Id);
                SendJson(stream, 200, GuestJson(existing));
                return;
            }

            string name;
            int character;
            if (!TryGetJsonString(body, "name", out name) || string.IsNullOrEmpty(name) ||
                !TryGetJsonInt(body, "character", out character) || character < 0 || character > 5)
            {
                SendJson(stream, 400, ErrorJson("Nombre o personaje no válidos."));
                return;
            }
            name = name.Trim();
            if (name.Length == 0) name = "Pirata";
            if (name.Length > 18) name = name.Substring(0, 18);

            string freshToken = !string.IsNullOrEmpty(token) && token.Length <= 64 ? token : NewToken();
            Guest guest = null;
            string error = null;
            lock (guestLock)
            {
                if (guests.Count >= MaxGuests)
                    error = "Ya hay 4 jugadores unidos. Solo caben 4 móviles.";
                else
                {
                    for (int i = 0; i < guests.Count; i++)
                        if (guests[i].CharacterId == character)
                            error = "Ese personaje ya está elegido. Elige otro.";
                    if (error == null)
                    {
                        int id = guests.Count; // orden de llegada = id de jugador
                        guest = new Guest(id, name, character, freshToken);
                        guests.Add(guest);
                    }
                }
            }

            if (error != null)
            {
                SendJson(stream, 200, ErrorJson(error));
                return;
            }

            int assigned = guest.Id;
            string guestName = guest.Name;
            int guestCharacter = guest.CharacterId;
            string guestToken = guest.Token;
            PostToMain(delegate()
            {
                if (session != null && session.Phase == GamePhase.Setup && session.Players.Count == assigned)
                    TryAddPlayer(new Guest(assigned, guestName, guestCharacter, guestToken));
                Action handler = GuestJoined;
                if (handler != null) handler();
            });

            SendJson(stream, 200, GuestJson(guest));
        }

        static string GuestJson(Guest g)
        {
            return "{\"ok\":true,\"id\":" + g.Id.ToString(CultureInfo.InvariantCulture)
                + ",\"name\":" + JsonString(g.Name)
                + ",\"character\":" + g.CharacterId.ToString(CultureInfo.InvariantCulture)
                + ",\"token\":" + JsonString(g.Token) + "}";
        }

        static bool ReadIds(string body, out int id, out int x, out int y, out int color)
        {
            id = -1;
            x = 0;
            y = 0;
            color = -1;
            return TryGetJsonInt(body, "id", out id)
                && TryGetJsonInt(body, "x", out x)
                && TryGetJsonInt(body, "y", out y)
                && TryGetJsonInt(body, "color", out color);
        }

        // ---------- traduccion a llamadas del nucleo ----------

        string PaintCore(int id, int x, int y, int color)
        {
            if (!HasGuest(id)) return ErrorJson("Ese id no está unido. Vuelve a unirte.");
            GameSession s = session;
            if (s == null) return ErrorJson("Todavía no hay una partida activa.");
            if (s.Phase != GamePhase.MinigameRunning || s.Round == null) return ErrorJson("Aún no hay un minijuego en curso.");
            if (!s.Round.IsParticipant(id)) return ErrorJson("No participas en este reto.");
            hasSeenRound = true;

            PaintResult result = s.Round.TryPaint(id, x, y, color);
            return PaintResultJson(result);
        }

        string EraseCore(int id, int x, int y)
        {
            if (!HasGuest(id)) return ErrorJson("Ese id no está unido. Vuelve a unirte.");
            GameSession s = session;
            if (s == null) return ErrorJson("Todavía no hay una partida activa.");
            if (s.Phase != GamePhase.MinigameRunning || s.Round == null) return ErrorJson("Aún no hay un minijuego en curso.");
            if (!s.Round.IsParticipant(id)) return ErrorJson("No participas en este reto.");
            hasSeenRound = true;

            PaintResult result = s.Round.TryErase(id, x, y);
            return PaintResultJson(result);
        }

        string FinishCore(int id)
        {
            if (!HasGuest(id)) return ErrorJson("Ese id no está unido. Vuelve a unirte.");
            GameSession s = session;
            if (s == null) return ErrorJson("Todavía no hay una partida activa.");
            if (s.Phase != GamePhase.MinigameRunning || s.Round == null) return ErrorJson("Aún no hay un minijuego en curso.");
            if (!s.Round.IsParticipant(id)) return ErrorJson("No participas en este reto.");
            hasSeenRound = true;

            if (!s.PressFinish(id)) return ErrorJson("No se pudo terminar el reto.");
            int winner = GetWinnerId(s);

            // En QR no hay modal de robo en el PC: el servidor elige la mejor fila de cada oponente
            // y cierra la resolución para que la partida siga sola en todos los dispositivos.
            if (s.Mode == GameMode.Simultaneous && s.Phase == GamePhase.AwaitingRowSelection && s.Round != null)
            {
                try { s.ResolveRewards(AutoSelectRows(s)); }
                catch (Exception ex) { Debug.LogWarning("[PhoneSessionServer] Robo automático: " + ex.Message); }
            }

            Action<int> handler = RemoteFinish;
            if (handler != null) handler(winner);
            return "{\"ok\":true,\"finished\":true,\"winnerId\":" + winner.ToString(CultureInfo.InvariantCulture) + "}";
        }

        static IDictionary<int, IDictionary<int, int>> AutoSelectRows(GameSession s)
        {
            var result = new Dictionary<int, IDictionary<int, int>>();
            var winners = s.RoundWinners;
            var opponents = RowRobbery.Opponents(winners, s.Round);
            int palette = s.Config.PaletteSize;
            foreach (int w in winners)
            {
                var byOpponent = new Dictionary<int, int>();
                foreach (int o in opponents)
                {
                    var grid = s.Round.GridOf(o);
                    int bestRow = 0, bestTotal = -1;
                    for (int row = 0; row < grid.Height; row++)
                    {
                        int[] counts = grid.RowCounts(row, palette);
                        int total = 0;
                        for (int c = 0; c < counts.Length; c++) total += counts[c];
                        if (total > bestTotal) { bestTotal = total; bestRow = row; }
                    }
                    byOpponent[o] = bestRow;
                }
                result[w] = byOpponent;
            }
            return result;
        }

        // El turno se juega desde el móvil: solo el jugador actual puede tirar el dado.
        string RollCore(int id)
        {
            if (!HasGuest(id)) return ErrorJson("Ese id no está unido. Vuelve a unirte.");
            GameSession s = session;
            if (s == null) return ErrorJson("Todavía no hay una partida activa.");
            if (s.CurrentPlayer == null || s.CurrentPlayer.Id != id) return ErrorJson("Ahora no es tu turno.");
            if (s.Phase != GamePhase.AwaitingMoveRoll) return ErrorJson("Ahora mismo no se puede tirar el dado.");
            MoveFace face;
            try { face = s.RollMoveDie(); }
            catch (Exception ex) { return ErrorJson(ex.Message); }
            Action<MoveFace> handler = RemoteRoll;
            if (handler != null) handler(face);
            return "{\"ok\":true,\"kind\":" + ((int)face.Kind).ToString(CultureInfo.InvariantCulture)
                + ",\"steps\":" + face.Steps.ToString(CultureInfo.InvariantCulture) + "}";
        }

        string ChooseCore(int id, int tile)
        {
            if (!HasGuest(id)) return ErrorJson("Ese id no está unido. Vuelve a unirte.");
            GameSession s = session;
            if (s == null) return ErrorJson("Todavía no hay una partida activa.");
            if (s.CurrentPlayer == null || s.CurrentPlayer.Id != id) return ErrorJson("Ahora no es tu turno.");
            if (s.Phase != GamePhase.AwaitingPathChoice) return ErrorJson("No hay una bifurcación pendiente.");
            try { s.ChoosePath(tile); }
            catch (Exception ex) { return ErrorJson(ex.Message); }
            Action handler = RemotePath;
            if (handler != null) handler();
            return "{\"ok\":true,\"tile\":" + tile.ToString(CultureInfo.InvariantCulture) + "}";
        }

        // Antes de empezar libera el puesto. Durante la partida conserva id, token y cuadrícula:
        // el jugador solo se marca como salido y puede volver con /rejoin donde lo dejó.
        string LeaveCore(int id)
        {
            Guest g = FindGuest(id);
            if (g == null) return ErrorJson("Ese id no está unido.");
            GameSession s = session;
            bool inMatch = s != null && s.Phase != GamePhase.Setup && s.Phase != GamePhase.GameOver;
            if (inMatch)
            {
                lock (guestLock) { g.Left = true; g.LastSeenUtc = DateTime.MinValue; }
                return "{\"ok\":true,\"reconnect\":true}";
            }

            lock (guestLock)
            {
                int index = -1;
                for (int i = 0; i < guests.Count; i++) if (guests[i].Id == id) { index = i; break; }
                if (index < 0) return ErrorJson("Ese id no está unido.");
                guests.RemoveAt(index);
                for (int i = 0; i < guests.Count; i++) guests[i].Id = i;
            }

            if (s != null && s.Phase == GamePhase.Setup) s.RemovePlayer(id);
            Action handler = GuestJoined;
            if (handler != null) handler();
            return "{\"ok\":true,\"reconnect\":false}";
        }

        // Cualquier jugador puede cerrar la partida si el otro no vuelve a conectarse.
        string AbandonCore(int id)
        {
            if (!HasGuest(id)) return ErrorJson("Ese id no está unido.");
            GameSession s = session;
            if (s == null || s.Phase == GamePhase.GameOver) return ErrorJson("No hay una partida en curso.");
            s.Abort();
            matchAbandoned = true;
            Action handler = GuestJoined;
            if (handler != null) handler();
            return "{\"ok\":true,\"abandoned\":true}";
        }

        static string PaintResultJson(PaintResult result)
        {
            switch (result)
            {
                case PaintResult.Ok: return "{\"ok\":true,\"result\":\"Ok\"}";
                case PaintResult.NoChange: return "{\"ok\":true,\"result\":\"NoChange\"}";
                case PaintResult.NoUnits: return ErrorJson("No te quedan unidades de ese color.");
                case PaintResult.Locked: return ErrorJson("Estás bloqueado por una penalización.");
                case PaintResult.OutOfBounds: return ErrorJson("Casilla fuera de la cuadrícula.");
                case PaintResult.InvalidColor: return ErrorJson("Color no válido.");
                case PaintResult.NotParticipant: return ErrorJson("No participas en este reto.");
                case PaintResult.Finished: return ErrorJson("El reto ya terminó.");
                default: return ErrorJson("No se pudo pintar.");
            }
        }

        // ---------- estado ----------

        string StateJson(string idText)
        {
            int id;
            if (!int.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out id)) id = -1;
            return RunOnMain(delegate() { return BuildStateJson(id); }, WaitingJson(-1, "El servidor está ocupado, reintentando...", false, -1, "", false));
        }

        string BuildStateJson(int id)
        {
            if (!HasGuest(id)) return WaitingJson(-1, "Vuelve a unirte para recibir el reto.");
            TouchGuest(id);   // prueba de vida: mantiene al jugador conectado

            GameSession s = session;
            if (s == null || s.Round == null)
            {
                // El nucleo borra Round al terminar: seguimos enviando el resultado un momento.
                bool resultAvailable = hasSeenRound && s != null && s.Phase != GamePhase.Setup && s.Phase != GamePhase.AwaitingOrderRoll;
                return WaitingJson(GuestCountUnsafe(), null, resultAvailable, GetWinnerId(s), TokenOf(id));
            }
            if (!s.Round.IsParticipant(id)) return WaitingJson(GuestCountUnsafe(), "Ahora mismo no participas en este reto.", false, -1, TokenOf(id));

            PixelGrid grid = s.Round.GridOf(id);
            if (grid == null) return WaitingJson(GuestCountUnsafe(), null, false, -1, TokenOf(id));
            hasSeenRound = true;

            int[] cells = grid.Snapshot();
            string[] colors;
            string[] names;
            lock (paletteLock)
            {
                colors = paletteColors.ToArray();
                names = paletteNames.ToArray();
            }
            int[] counts = grid.CountsByColor(colors.Length);

            StringBuilder sb = new StringBuilder(512);
            sb.Append("{\"phase\":\"minigame\"");
            sb.Append(",\"token\":").Append(JsonString(TokenOf(id)));
            sb.Append(",\"remaining\":").Append(FloatJson(s.Round.TimeRemaining));
            sb.Append(",\"locked\":").Append(s.Round.LockRemaining(id) > 0f ? "true" : "false");
            sb.Append(",\"width\":").Append(grid.Width.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"height\":").Append(grid.Height.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"grid\":").Append(JsonArrayInt(cells));
            sb.Append(",\"counts\":").Append(JsonArrayInt(counts));
            sb.Append(",\"colors\":").Append(JsonArrayString(colors));
            sb.Append(",\"colorNames\":").Append(JsonArrayString(names));
            sb.Append(",\"category\":").Append(((int)s.Round.Category).ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"finished\":").Append(s.Round.Finished || s.Phase != GamePhase.MinigameRunning ? "true" : "false");
            sb.Append(",\"winnerId\":").Append(GetWinnerId(s).ToString(CultureInfo.InvariantCulture));
            var fig = s.Round.Figure;
            if (fig != null)
            {
                sb.Append(",\"figure\":{\"w\":").Append(fig.Width.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"h\":").Append(fig.Height.ToString(CultureInfo.InvariantCulture));
                sb.Append(",\"cells\":").Append(JsonArrayInt(fig.Cells)).Append('}');
            }
            AppendMatchState(sb, s);
            sb.Append('}');
            return sb.ToString();
        }

        string TokenOf(int id)
        {
            Guest g = FindGuest(id);
            return g == null ? "" : g.Token;
        }

        string WaitingJson(int joined, string message, bool resultAvailable = false, int winnerId = -1, string token = "", bool includeMatch = true)
        {
            if (joined < 0) joined = GuestCountUnsafe();
            if (matchAbandoned && string.IsNullOrEmpty(message)) message = "La partida fue abandonada.";
            List<int> ids = new List<int>();
            List<string> names = new List<string>();
            List<int> characters = new List<int>();
            List<bool> online = new List<bool>();
            lock (guestLock)
            {
                for (int i = 0; i < guests.Count; i++)
                {
                    ids.Add(guests[i].Id);
                    names.Add(guests[i].Name);
                    characters.Add(guests[i].CharacterId);
                    online.Add(guests[i].Online);
                }
            }
            StringBuilder sb = new StringBuilder(256);
            sb.Append("{\"phase\":\"waiting\",\"joined\":").Append(joined.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(token)) sb.Append(",\"token\":").Append(JsonString(token));
            sb.Append(",\"guests\":").Append(JsonArrayInt(ids));
            sb.Append(",\"names\":").Append(JsonArrayString(names));
            sb.Append(",\"characters\":").Append(JsonArrayInt(characters));
            sb.Append(",\"online\":").Append(JsonArrayBool(online));
            if (matchAbandoned) sb.Append(",\"abandoned\":true");
            if (resultAvailable) sb.Append(",\"finished\":true,\"winnerId\":").Append(winnerId.ToString(CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(message)) sb.Append(",\"message\":").Append(JsonString(message));
            if (includeMatch) AppendMatchState(sb, session);
            sb.Append('}');
            return sb.ToString();
        }

        // Estado completo de la partida para que el móvil no sea solo un lienzo: mapa, fase,
        // turno, posiciones, dado y últimas jugadas. Se usa tanto en waiting como en minigame.
        void AppendMatchState(StringBuilder sb, GameSession s)
        {
            sb.Append(",\"game\":{\"map\":").Append(JsonString(matchMap));
            sb.Append(",\"mode\":").Append(JsonString(matchMode));
            sb.Append(",\"phase\":").Append(JsonString(s == null ? "sala" : PhaseName(s.Phase)));
            sb.Append(",\"abandoned\":").Append(matchAbandoned || (s != null && s.Aborted) ? "true" : "false");
            var pids = new List<int>();
            var pnames = new List<string>();
            var pchars = new List<int>();
            var ptiles = new List<int>();
            var pdone = new List<bool>();
            var pout = new List<bool>();
            var ponline = new List<bool>();
            var order = new List<int>();
            int current = -1;
            int diceKind = -1, diceSteps = 0;
            var logLines = new List<string>();
            if (s != null)
            {
                foreach (var p in s.Players)
                {
                    pids.Add(p.Id); pnames.Add(p.Name); pchars.Add(p.CharacterId); ptiles.Add(p.TileId);
                    pout.Add(p.Disqualified);
                    pdone.Add(s.Round != null && s.Round.IsPlayerDone(p.Id));
                    ponline.Add(IsGuestOnline(p.Id));
                }
                order.AddRange(s.TurnOrder);
                if (s.CurrentPlayer != null) current = s.CurrentPlayer.Id;
                diceKind = (int)s.LastMoveFace.Kind;
                diceSteps = s.LastMoveFace.Steps;
                for (int i = Math.Max(0, s.Log.Count - 4); i < s.Log.Count; i++)
                {
                    string line = DescribeEvent(s, s.Log[i]);
                    if (!string.IsNullOrEmpty(line)) logLines.Add(line);
                }
            }
            sb.Append(",\"current\":").Append(current.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"order\":").Append(JsonArrayInt(order));
            sb.Append(",\"options\":").Append(JsonArrayInt(s == null ? new List<int>() : s.PathOptions));
            sb.Append(",\"pids\":").Append(JsonArrayInt(pids));
            sb.Append(",\"pnames\":").Append(JsonArrayString(pnames));
            sb.Append(",\"pchars\":").Append(JsonArrayInt(pchars));
            sb.Append(",\"ptiles\":").Append(JsonArrayInt(ptiles));
            sb.Append(",\"pdone\":").Append(JsonArrayBool(pdone));
            sb.Append(",\"pout\":").Append(JsonArrayBool(pout));
            sb.Append(",\"ponline\":").Append(JsonArrayBool(ponline));
            sb.Append(",\"diceKind\":").Append(diceKind.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"diceSteps\":").Append(diceSteps.ToString(CultureInfo.InvariantCulture));
            sb.Append(",\"log\":").Append(JsonArrayString(logLines));
            sb.Append('}');
        }

        static string PhaseName(GamePhase p)
        {
            switch (p)
            {
                case GamePhase.Setup: return "sala";
                case GamePhase.AwaitingOrderRoll: return "dado de salida";
                case GamePhase.AwaitingMoveRoll: return "turno · tira el dado";
                case GamePhase.AwaitingPathChoice: return "elige camino";
                case GamePhase.MinigameRunning: return "minijuego";
                case GamePhase.AwaitingRowSelection: return "roba una fila";
                default: return "fin de partida";
            }
        }

        static string PlayerName(GameSession s, int id)
        {
            if (s == null || id < 0 || id >= s.Players.Count) return "Un pirata";
            return s.Players[id].Name;
        }

        static string DescribeEvent(GameSession s, GameEvent e)
        {
            switch (e.Type)
            {
                case GameEventType.OrderDetermined: return "Orden de llegada al QR";
                case GameEventType.MoveRolled: return PlayerName(s, e.PlayerId) + ": " + GameText.FaceText(new MoveFace((MoveFaceKind)e.A, e.B));
                case GameEventType.MinigameStarted: return "Reto de " + GameText.CategoryName((Category)e.A);
                case GameEventType.MinigameFinished: return e.A == (int)FinishReason.Timeout ? "Se acabó el tiempo" : PlayerName(s, e.PlayerId) + " terminó";
                case GameEventType.NoWinnerInMinigame: return "Nadie puntuó";
                case GameEventType.RewardsApplied: return "Filas robadas: " + e.A;
                case GameEventType.PlayerDisqualified: return PlayerName(s, e.PlayerId) + " queda fuera";
                case GameEventType.GameOver: return "Fin de la partida";
                default: return null;
            }
        }

        bool HasGuest(int id)
        {
            lock (guestLock)
                for (int i = 0; i < guests.Count; i++)
                    if (guests[i].Id == id) return true;
            return false;
        }

        Guest FindGuest(int id)
        {
            lock (guestLock)
                for (int i = 0; i < guests.Count; i++)
                    if (guests[i].Id == id) return guests[i];
            return null;
        }

        Guest FindGuestByToken(string token)
        {
            if (string.IsNullOrEmpty(token)) return null;
            lock (guestLock)
                for (int i = 0; i < guests.Count; i++)
                    if (string.Equals(guests[i].Token, token, StringComparison.Ordinal)) return guests[i];
            return null;
        }

        void TouchGuest(int id)
        {
            Guest g = FindGuest(id);
            if (g != null) { lock (guestLock) { g.LastSeenUtc = DateTime.UtcNow; g.Left = false; } }
        }

        bool IsGuestOnline(int id)
        {
            Guest g = FindGuest(id);
            return g != null && g.Online;
        }

        static string NewToken() { return Guid.NewGuid().ToString("N"); }

        int GuestCountUnsafe()
        {
            lock (guestLock) return guests.Count;
        }

        static int GetWinnerId(GameSession s)
        {
            if (s == null || s.RoundWinners == null || s.RoundWinners.Count == 0) return -1;
            return s.RoundWinners[0];
        }

        static string FloatJson(float value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        // ---------- HTTP y JSON manual (sin System.Text.Json ni paquetes externos) ----------

        static void SendJson(NetworkStream stream, int status, string json)
        {
            SendResponse(stream, status, "application/json; charset=utf-8", json);
        }

        static void SendResponse(NetworkStream stream, int status, string contentType, string body)
        {
            byte[] bytes = string.IsNullOrEmpty(body) ? new byte[0] : Encoding.UTF8.GetBytes(body);
            string header = "HTTP/1.1 " + status.ToString(CultureInfo.InvariantCulture) + " " + Reason(status) + "\r\n"
                + "Content-Type: " + contentType + "\r\n"
                + "Content-Length: " + bytes.Length.ToString(CultureInfo.InvariantCulture) + "\r\n"
                + "Access-Control-Allow-Origin: *\r\n"
                + "Access-Control-Allow-Methods: GET, POST, OPTIONS\r\n"
                + "Access-Control-Allow-Headers: Content-Type\r\n"
                + "Cache-Control: no-store\r\n"
                + "Connection: close\r\n\r\n";
            byte[] head = Encoding.ASCII.GetBytes(header);
            stream.Write(head, 0, head.Length);
            if (bytes.Length > 0) stream.Write(bytes, 0, bytes.Length);
            stream.Flush();
        }

        static string Reason(int status)
        {
            switch (status)
            {
                case 200: return "OK";
                case 204: return "No Content";
                case 400: return "Bad Request";
                case 404: return "Not Found";
                case 405: return "Method Not Allowed";
                default: return "Internal Server Error";
            }
        }

        static bool TryReadRequest(NetworkStream stream, out string method, out string path, out string body)
        {
            method = "";
            path = "";
            body = "";

            List<byte> raw = new List<byte>();
            byte[] chunk = new byte[1024];
            int separator = -1;
            while (raw.Count < MaxRequestBytes)
            {
                int want = Math.Min(chunk.Length, MaxRequestBytes - raw.Count);
                int n = stream.Read(chunk, 0, want);
                if (n <= 0) break;
                for (int i = 0; i < n; i++) raw.Add(chunk[i]);
                separator = IndexOfCrlfCrlf(raw);
                if (separator >= 0) break;
            }
            if (separator < 0) return false;

            string header = Encoding.UTF8.GetString(raw.ToArray(), 0, separator);
            string[] lines = header.Split(new string[] { "\r\n" }, StringSplitOptions.None);
            if (lines.Length == 0) return false;
            string[] parts = lines[0].Split(' ');
            if (parts.Length < 2) return false;
            method = parts[0].ToUpperInvariant();
            path = parts[1];

            int contentLength = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon < 0) continue;
                string key = lines[i].Substring(0, colon).Trim();
                if (string.Equals(key, "Content-Length", StringComparison.OrdinalIgnoreCase))
                    int.TryParse(lines[i].Substring(colon + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out contentLength);
            }
            if (contentLength < 0 || contentLength > MaxBodyBytes) return false;

            int bodyStart = separator + 4;
            int total = bodyStart + contentLength;
            if (total > MaxRequestBytes) return false;
            while (raw.Count < total)
            {
                int want = Math.Min(chunk.Length, total - raw.Count);
                int n = stream.Read(chunk, 0, want);
                if (n <= 0) return false;
                for (int i = 0; i < n; i++) raw.Add(chunk[i]);
            }
            if (contentLength > 0) body = Encoding.UTF8.GetString(raw.ToArray(), bodyStart, contentLength);
            return true;
        }

        static int IndexOfCrlfCrlf(List<byte> data)
        {
            for (int i = 0; i + 3 < data.Count; i++)
                if (data[i] == 13 && data[i + 1] == 10 && data[i + 2] == 13 && data[i + 3] == 10) return i;
            return -1;
        }

        static string ParseQuery(string query, string key)
        {
            if (string.IsNullOrEmpty(query)) return "";
            string[] pairs = query.Split('&');
            for (int i = 0; i < pairs.Length; i++)
            {
                int eq = pairs[i].IndexOf('=');
                if (eq < 0) continue;
                try
                {
                    if (string.Equals(Uri.UnescapeDataString(pairs[i].Substring(0, eq)), key, StringComparison.OrdinalIgnoreCase))
                        return Uri.UnescapeDataString(pairs[i].Substring(eq + 1));
                }
                catch (Exception) { }
            }
            return "";
        }

        static string ErrorJson(string message)
        {
            return "{\"ok\":false,\"error\":" + JsonString(message) + "}";
        }

        static string JsonString(string value)
        {
            if (value == null) return "null";
            StringBuilder sb = new StringBuilder(value.Length + 2);
            sb.Append('"');
            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                switch (c)
                {
                    case '\\': sb.Append("\\\\"); break;
                    case '"': sb.Append("\\\""); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        static string JsonArrayInt(IList<int> values)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append('[');
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(values[i].ToString(CultureInfo.InvariantCulture));
            }
            sb.Append(']');
            return sb.ToString();
        }

        static string JsonArrayString(IList<string> values)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append('[');
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(JsonString(values[i]));
            }
            sb.Append(']');
            return sb.ToString();
        }

        static string JsonArrayBool(IList<bool> values)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append('[');
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(values[i] ? "true" : "false");
            }
            sb.Append(']');
            return sb.ToString();
        }

        static bool TryGetJsonString(string json, string key, out string value)
        {
            value = "";
            if (string.IsNullOrEmpty(json)) return false;
            int i = ValueStart(json, key);
            if (i < 0 || i >= json.Length || json[i] != '"') return false;
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < json.Length)
            {
                char c = json[i++];
                if (c == '"') { value = sb.ToString(); return true; }
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= json.Length) return false;
                char e = json[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > json.Length) return false;
                        int code;
                        if (!int.TryParse(json.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) return false;
                        i += 4;
                        sb.Append((char)code);
                        break;
                    default: return false;
                }
            }
            return false;
        }

        static bool TryGetJsonInt(string json, string key, out int value)
        {
            value = 0;
            int i = ValueStart(json, key);
            if (i < 0 || i >= json.Length) return false;
            if (json[i] == '"')
            {
                string text;
                return TryGetJsonString(json, key, out text)
                    && int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
            }
            int start = i;
            if (json[i] == '-' || json[i] == '+') i++;
            while (i < json.Length && json[i] >= '0' && json[i] <= '9') i++;
            if (i == start || (i == start + 1 && (json[start] == '-' || json[start] == '+'))) return false;
            return int.TryParse(json.Substring(start, i - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        static int ValueStart(string json, string key)
        {
            if (string.IsNullOrEmpty(json)) return -1;
            string needle = "\"" + key + "\"";
            int i = json.IndexOf(needle, StringComparison.Ordinal);
            if (i < 0) return -1;
            i += needle.Length;
            while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
            if (i >= json.Length || json[i] != ':') return -1;
            i++;
            while (i < json.Length && char.IsWhiteSpace(json[i])) i++;
            return i;
        }

        // El QR debe usar la IP de la WiFi, no la de la tarjeta virtual de WSL/Hyper-V. Esas se
        // descartan por nombre/tipo (y por no tener puerta de enlace), no por su rango de IP:
        // una WiFi real tambien puede usar 172.16-31 (por ejemplo 172.25.3.146).
        // Buscamos la interfaz activa con puerta de enlace IPv4 y preferimos WiFi.
        static string DetectLanIp()
        {
            try
            {
                IPAddress best = null;
                int bestScore = -1;
                foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic == null || nic.OperationalStatus != OperationalStatus.Up) continue;
                    string name = nic.Name != null ? nic.Name.ToLowerInvariant() : "";
                    if (name.Contains("wsl") || name.Contains("hyper-v") || name.Contains("vethernet") ||
                        name.Contains("virtual") || name.Contains("vpn") || name.Contains("tap"))
                        continue;

                    IPInterfaceProperties props = nic.GetIPProperties();
                    bool hasGateway = false;
                    foreach (GatewayIPAddressInformation gw in props.GatewayAddresses)
                    {
                        if (gw.Address.AddressFamily == AddressFamily.InterNetwork &&
                            !IPAddress.IsLoopback(gw.Address)) { hasGateway = true; break; }
                    }
                    if (!hasGateway) continue;

                    int score = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ? 3 :
                        nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 2 : 1;
                    foreach (UnicastIPAddressInformation unicast in props.UnicastAddresses)
                    {
                        IPAddress a = unicast.Address;
                        if (a == null || a.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a)) continue;
                        byte[] b = a.GetAddressBytes();
                        if (b.Length < 4 || b[0] == 169 && b[1] == 254) continue;
                        if (score > bestScore) { best = a; bestScore = score; }
                    }
                }
                if (best != null) return best.ToString();
            }
            catch (Exception) { }

            // Segundo intento: DNS. Primero se prefieren IP fuera de 172.16-31 (rango tipico de
            // WSL/Hyper-V); si la WiFi real usa ese rango, se aceptan en una segunda pasada.
            try
            {
                IPHostEntry host = Dns.GetHostEntry(Dns.GetHostName());
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int i = 0; i < host.AddressList.Length; i++)
                    {
                        IPAddress a = host.AddressList[i];
                        if (a == null || a.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(a)) continue;
                        byte[] b = a.GetAddressBytes();
                        if (b.Length < 4 || b[0] == 169 && b[1] == 254) continue;
                        bool virtualRange = b[0] == 172 && b[1] >= 16 && b[1] <= 31;
                        if (virtualRange != (pass == 1)) continue;
                        return a.ToString();
                    }
                }
            }
            catch (Exception) { }
            return "127.0.0.1";
        }
    }
}
