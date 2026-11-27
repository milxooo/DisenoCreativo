using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using RobaColores.Game.Core;
using RobaColores.Game.Network;
using RobaColores.Map;

namespace RobaColores.Game.Presentation
{
    // Conecta el nucleo (GameSession) con el mapa, los peones y la interfaz de una partida en un solo dispositivo.
    // Toda la logica de reglas vive en el nucleo; aqui solo se muestra el estado y se envian ordenes.
    public sealed class GameController : MonoBehaviour
    {
        sealed class PlayerHudRow
        {
            public Image background, accent;
            public RawImage portrait;
            public Text details, inventory;
        }

        [SerializeField] GameContent content;
        [Tooltip("Solo pruebas: juega la partida sola para comprobar que el flujo completo funciona.")]
        [SerializeField] bool autopilot;
        [Tooltip("Solo pruebas: permite abrir Partida directamente (sin pasar por el menu), con jugadores y personajes por defecto.")]
        [SerializeField] bool allowDirectStart;

        float autopilotTimer;
        bool autopilotLingered;
        float minigameStartedAt;
        GameSession session;
        MapBoard board;
        Canvas canvas;
        Camera gameCamera;
        Vector3 cameraHomePosition;
        Quaternion cameraHomeRotation;
        float cameraHomeSize;
        float cameraHomeNearClip;
        float cameraHomeFieldOfView;
        float cameraHomeMatchFov;
        bool cameraHomeOrthographic;
        bool cameraHomeReady;
        bool cameraPerspective;
        bool cameraFollowing;
        Transform cameraPawn;
        Vector3 cameraForward;
        readonly List<Renderer> cameraHiddenRenderers = new List<Renderer>();

        readonly List<string> names = new List<string>();
        readonly List<Color> colors = new List<Color>();
        readonly List<string> characterNames = new List<string>();
        readonly Dictionary<int, Transform> pawns = new Dictionary<int, Transform>();
        readonly List<Transform> billboards = new List<Transform>();
        readonly List<Material> artworkMaterials = new List<Material>();
        readonly List<PlayerHudRow> playerHudRows = new List<PlayerHudRow>();
        readonly Queue<GameEvent> moves = new Queue<GameEvent>();
        readonly List<string> log = new List<string>();
        readonly List<GameObject> markers = new List<GameObject>();

        bool busy;
        bool orderPending;
        bool pendingResults;
        string lastRoll = "";

        // Interfaz
        RectTransform modalLayer, actionBar, pathPanel;
        Text banner, playersText, logTitle, logText;
        Image hudPanel, bannerPanel, logPanel;
        Button rollButton, exitButton;
        MinigameView minigame;
        Dice3DView diceOrder, diceMove;
        const int OrderDiceLayer = 30;         // capa exclusiva del dado de salida, fuera del canvas
        Camera orderDiceCamera;
        RenderTexture orderDiceTexture;
        Text diceResult, orderRollResult;
        PhoneSessionServer phoneServer;

        // Flujo de robo de filas
        List<KeyValuePair<int, int>> stealQueue;
        int stealIndex;
        Dictionary<int, IDictionary<int, int>> selections;

        void Awake()
        {
            if (content == null) { Debug.LogError("GameController necesita el asset GameContent."); enabled = false; return; }
            // Si se pulsa Play estando en esta escena sin haber elegido personajes en el menu, se vuelve al menu.
            if (!SessionSetup.HasSelection && !allowDirectStart)
            {
                enabled = false;
                SceneManager.LoadScene("Menu");
                return;
            }
            UiKit.Font = content.uiFont;
            LoadSelectedMap();
            board = FindFirstObjectByType<MapBoard>();
            if (board == null) { Debug.LogError("No hay MapBoard en la escena."); enabled = false; return; }
            UiKit.EnsureEventSystem();
            canvas = UiKit.CreateCanvas("GameCanvas", 10);
            canvas.GetComponent<CanvasScaler>().matchWidthOrHeight = 1f;
            BuildHud();
        }

        void Start()
        {
            if (!enabled) return;
            gameCamera = Camera.main;
            if (gameCamera == null) gameCamera = FindFirstObjectByType<Camera>();
            if (gameCamera != null)
            {
                // Los prefabs nuevos traian un zoom calculado sobre el terreno acolchado y el tablero
                // se veia lejos. El catálogo define el encuadre pensado para cada ruta.
                var def = MapCatalog.Get(SessionSetup.MapId);
                if (def != null && def.CameraSize > 0f) gameCamera.orthographicSize = def.CameraSize;
                cameraHomePosition = gameCamera.transform.position;
                cameraHomeRotation = gameCamera.transform.rotation;
                cameraHomeSize = gameCamera.orthographicSize;
                cameraHomeNearClip = gameCamera.nearClipPlane;
                cameraHomeFieldOfView = gameCamera.fieldOfView;
                cameraHomeOrthographic = gameCamera.orthographic;
                cameraHomeMatchFov = ComputeHomeMatchFov();
                cameraHomeReady = true;
            }
            if (gameCamera != null)
            {
                // El dado que decide quien empieza se renderiza a una textura y se muestra DENTRO del
                // modal: un objeto 3D pegado a la camara quedaria tapado por el canvas ScreenSpaceOverlay.
                gameCamera.cullingMask &= ~(1 << OrderDiceLayer);
                var cameraObject = new GameObject("CamaraDadoOrden");
                orderDiceCamera = cameraObject.AddComponent<Camera>();
                orderDiceCamera.orthographic = true;
                orderDiceCamera.orthographicSize = 2f;
                orderDiceCamera.nearClipPlane = 0.1f;
                orderDiceCamera.farClipPlane = 12f;
                orderDiceCamera.clearFlags = CameraClearFlags.SolidColor;
                orderDiceCamera.backgroundColor = Color.clear;
                orderDiceCamera.cullingMask = 1 << OrderDiceLayer;
                orderDiceCamera.depth = -10f;
                orderDiceCamera.allowHDR = false;
                orderDiceCamera.allowMSAA = false;
                orderDiceTexture = new RenderTexture(256, 256, 24, RenderTextureFormat.ARGB32);
                orderDiceTexture.name = "DadoOrdenRT";
                orderDiceTexture.filterMode = FilterMode.Point;
                orderDiceCamera.targetTexture = orderDiceTexture;

                diceOrder = Dice3DView.Create(orderDiceCamera, Dice3DView.Kind.Order, OrderDiceLayer);
                diceMove = Dice3DView.Create(gameCamera, Dice3DView.Kind.Movement);
            }
            if (diceOrder != null) diceOrder.SetVisible(false);
            if (diceMove != null) diceMove.SetVisible(false);

            // Los jugadores vienen del menu (seleccion confirmada). Si la escena se abre sola, se usan los primeros personajes.
            var setup = new List<PlayerSetup>(SessionSetup.Players);
            if (setup.Count == 0)
                for (int i = 0; i < content.settings.maxPlayers; i++) setup.Add(new PlayerSetup { number = i + 1, characterIndex = i % content.characters.Count, name = "Jugador " + (i + 1) });
            var config = content.BuildConfig();
            config.Mode = SessionSetup.Mode;
            if (!SessionSetup.HasSelection) config.AllowRepeatedCharacters = true;   // solo para pruebas sin menu
            session = new GameSession(config, board.BuildGraph(), content.BuildCatalog(), new SystemRandomSource());
            session.Event += OnEvent;

            phoneServer = PhoneSessionServer.Instance;
            if (phoneServer == null && config.Mode == GameMode.Simultaneous)
            {
                var host = new GameObject("ServidorMoviles");
                phoneServer = host.AddComponent<PhoneSessionServer>();
            }
            if (phoneServer != null && phoneServer.IsRunning)
            {
                // Attach ya anade a los invitados en orden de llegada: no hay que volver a AddPlayer.
                phoneServer.Attach(session);
                phoneServer.RemoteRoll += OnRemoteRoll;
                phoneServer.RemotePath += OnRemotePath;
                phoneServer.RemoteFinish += OnRemoteFinish;
                var hex = new List<string>();
                var names = new List<string>();
                foreach (var e in content.palette.entries)
                {
                    hex.Add("#" + ColorUtility.ToHtmlStringRGB(e.color));
                    names.Add(e.name);
                }
                phoneServer.SetPalette(hex, names);
                var mapDef = MapCatalog.Get(SessionSetup.MapId);
                phoneServer.SetMatchInfo(mapDef != null ? mapDef.Name : "Isla pirata",
                    config.Mode == GameMode.Simultaneous ? "Simultáneo · QR" : "Por turnos");
            }

            if (session.Players.Count == 0)
                for (int i = 0; i < setup.Count; i++) session.AddPlayer(setup[i].name, setup[i].characterIndex);

            var players = new List<PlayerState>(session.Players);
            foreach (var p in players)
            {
                int characterIndex = Mathf.Clamp(p.CharacterId, 0, content.characters.Count - 1);
                var character = content.characters[characterIndex];
                names.Add(p.Name);
                colors.Add(character.mainColor);
                characterNames.Add(character.displayName);
                var pawn = Instantiate(character.pawnPrefab).transform;
                pawn.name = "Peon_" + p.Name;
                pawn.localScale = Vector3.one * 1.6f;   // legible a la escala del mapa
                ConfigurePawnArtwork(pawn, characterIndex);
                pawns[p.Id] = pawn;
            }
            int rows = session.Players.Count;
            BuildPlayerHud();
            UiKit.Place(hudPanel.rectTransform, 0, 1, 0, 1, 18, -(70 + 52 * rows), 360, -12);
            MenuWidgets.Abs(playersText.rectTransform, 12, 12 + 52 * rows, 318, 28);
            session.StartGame();
            foreach (var p in session.Players) pawns[p.Id].position = PawnPosition(p.Id, p.TileId);
            StartCoroutine(Settle());
        }

        // La escena de partida trae el MapaA por defecto. Si el menu eligio otro mapa, se sustituye
        // por el prefab generado (Assets/Resources/Maps). Asi basta una sola escena de juego.
        void LoadSelectedMap()
        {
            string id = SessionSetup.MapId;
            if (string.IsNullOrEmpty(id) || id == "MapaA") return;
            var prefab = Resources.Load<GameObject>("Maps/" + id);
            if (prefab == null) { Debug.LogWarning("No se encontro el mapa '" + id + "'. Se usa MapaA."); return; }
            var previous = FindFirstObjectByType<MapBoard>();
            if (previous != null) previous.gameObject.SetActive(false);
            Instantiate(prefab);
        }

        // ---------------- Ordenes del jugador ----------------

        void Act(Action command)
        {
            if (busy) return;
            try { command(); }
            catch (Exception e) { Debug.LogException(e); }
            StartCoroutine(Settle());
        }

        void RollDice()
        {
            if (busy || session == null || session.Phase != GamePhase.AwaitingMoveRoll) return;
            try
            {
                var face = session.RollMoveDie();
                int index = face.Kind == MoveFaceKind.Advance ? Mathf.Clamp(face.Steps - 1, 0, 3)
                    : face.Kind == MoveFaceKind.LoseTurn ? 4 : 5;
                StartCoroutine(ShowDiceRoll(diceMove, index, GameText.FaceText(face)));
            }
            catch (Exception e) { Debug.LogException(e); StartCoroutine(Settle()); }
        }

        // El móvil manda la orden; el dado 3D y el movimiento de peones se animan en el PC igual que si se pulsara Espacio.
        void OnRemoteRoll(MoveFace face)
        {
            if (busy || session == null || session.Mode != GameMode.Simultaneous) return;
            int index = face.Kind == MoveFaceKind.Advance ? Mathf.Clamp(face.Steps - 1, 0, 3)
                : face.Kind == MoveFaceKind.LoseTurn ? 4 : 5;
            StartCoroutine(ShowDiceRoll(diceMove, index, GameText.FaceText(face)));
        }

        void OnRemotePath()
        {
            if (session == null || session.Mode != GameMode.Simultaneous) return;
            StartCoroutine(Settle());
        }

        // Terminar en el móvil cierra el reto en todas partes. Se muestra el resultado un instante
        // y se continúa automáticamente: nadie tiene que pulsar TERMINAR ni CONTINUAR en el PC.
        void OnRemoteFinish(int winnerId)
        {
            if (session == null || session.Mode != GameMode.Simultaneous) return;
            StartCoroutine(RemoteFinishSequence());
        }

        IEnumerator RemoteFinishSequence()
        {
            while (busy) yield return null;
            pendingResults = true;
            Refresh();
            yield return new WaitForSecondsRealtime(1.8f);
            pendingResults = false;
            Refresh();
        }

        void RollOrderDie()
        {
            if (busy || session == null || session.Phase != GamePhase.AwaitingOrderRoll) return;
            try
            {
                int roll = session.RollOrderDie();
                StartCoroutine(ShowDiceRoll(diceOrder, Mathf.Clamp(roll - 1, 0, 5), "SALIÓ EL " + roll));
            }
            catch (Exception e) { Debug.LogException(e); StartCoroutine(Settle()); }
        }

        // El dado 3D gira con la cara ya decidida por el nucleo; despues se mueven los peones.
        IEnumerator ShowDiceRoll(Dice3DView view, int faceIndex, string result)
        {
            busy = true;
            bool isOrder = view == diceOrder;
            if (view == null) { busy = false; StartCoroutine(Settle()); yield break; }
            view.SetVisible(true);
            if (diceResult != null && !isOrder)
            {
                diceResult.text = "LANZANDO...";
                diceResult.gameObject.SetActive(true);
            }
            if (orderRollResult != null && isOrder)
            {
                orderRollResult.text = "LANZANDO...";
                orderRollResult.gameObject.SetActive(true);
            }
            bool done = false;
            view.Roll(faceIndex, () => done = true);
            while (!done) yield return null;
            if (diceResult != null && !isOrder) diceResult.text = result;
            if (orderRollResult != null && isOrder) orderRollResult.text = result;
            yield return new WaitForSecondsRealtime(0.55f);
            if (diceResult != null) diceResult.gameObject.SetActive(false);
            if (isOrder) view.ShowFace(faceIndex);   // se queda a la vista hasta que se cierre el modal
            else view.SetVisible(false);
            busy = false;
            yield return Settle();
        }

        void ChoosePath(int tileId) { ClearMarkers(); Act(() => session.ChoosePath(tileId)); }

        void OnFinishPressed(int playerId) { Act(() => session.PressFinish(playerId)); }

        void Update()
        {
            LayoutActionBar();
            if (session == null || busy) return;
            if (session.Aborted && pendingResults) { pendingResults = false; Refresh(); return; }
            if (autopilot) AutopilotStep();
            if (session.Phase == GamePhase.MinigameRunning)
            {
                session.Tick(Time.deltaTime);
                if (session.Phase != GamePhase.MinigameRunning) StartCoroutine(Settle());
                else if (minigame != null) minigame.Tick();
            }
            else if (session.Phase == GamePhase.AwaitingMoveRoll && !orderPending && rollButton.gameObject.activeSelf
                     && Keyboard.current != null && Keyboard.current.spaceKey.wasPressedThisFrame)
            {
                RollDice();
            }
        }

        void LayoutActionBar()
        {
            if (actionBar == null) return;
            float canvasWidth = ((RectTransform)canvas.transform).rect.width;
            if (canvasWidth <= 0f) return;
            const float gap = 12f, maxWidth = 540f, minWidth = 360f;
            float available = canvasWidth - 720f - gap * 2f;
            float width = Mathf.Clamp(available, minWidth, maxWidth);
            if (available < minWidth)
            {
                float right = canvasWidth * 0.5f - 372f;
                UiKit.Place(actionBar, 0.5f, 0f, 0.5f, 0f, right - width, 14f, right, 112f);
            }
            else
            {
                UiKit.Place(actionBar, 0.5f, 0f, 0.5f, 0f, -width * 0.5f, 14f, width * 0.5f, 112f);
            }
        }

        void LateUpdate()
        {
            var camera = gameCamera != null ? gameCamera : Camera.main;
            if (camera == null) return;
            UpdateCamera(camera);
            foreach (var billboard in billboards)
            {
                if (billboard != null)
                    billboard.rotation = Quaternion.LookRotation(camera.transform.position - billboard.position, Vector3.up);
            }
        }

        float ComputeHomeMatchFov()
        {
            if (!cameraHomeOrthographic) return cameraHomeFieldOfView;
            Vector3 forward = cameraHomeRotation * Vector3.forward;
            float distance = forward.y < -0.0001f
                ? -cameraHomePosition.y / forward.y
                : 40f;
            distance = Mathf.Max(1f, distance);
            return Mathf.Clamp(2f * Mathf.Atan(cameraHomeSize / distance) * Mathf.Rad2Deg, 35f, 75f);
        }

        void BeginPawnView()
        {
            cameraFollowing = true;
            if (gameCamera == null || !cameraHomeReady) return;
            if (!cameraPerspective)
            {
                cameraPerspective = true;
                gameCamera.orthographic = false;
                gameCamera.fieldOfView = cameraHomeMatchFov;
            }
            gameCamera.nearClipPlane = 0.05f;
        }

        void EndPawnView()
        {
            cameraFollowing = false;
            if (gameCamera == null) RestoreCameraPawn();
        }

        void FocusCameraPawn(Transform pawn)
        {
            if (cameraPawn == pawn) return;
            RestoreCameraPawn();
            cameraPawn = pawn;
        }

        void HideCameraPawn()
        {
            if (cameraPawn == null || cameraHiddenRenderers.Count > 0) return;
            foreach (var renderer in cameraPawn.GetComponentsInChildren<Renderer>(true))
            {
                if (!renderer.enabled) continue;
                renderer.enabled = false;
                cameraHiddenRenderers.Add(renderer);
            }
        }

        void RestoreCameraPawn()
        {
            foreach (var renderer in cameraHiddenRenderers)
                if (renderer != null) renderer.enabled = true;
            cameraHiddenRenderers.Clear();
            cameraPawn = null;
        }

        void UpdateCamera(Camera camera)
        {
            if (!cameraHomeReady) return;
            Vector3 targetPosition = cameraHomePosition;
            Quaternion targetRotation = cameraHomeRotation;
            float targetSize = cameraHomeSize;
            float targetFov = cameraPerspective ? cameraHomeMatchFov : cameraHomeFieldOfView;

            if (cameraFollowing && cameraPawn != null)
            {
                Vector3 forward = cameraForward.sqrMagnitude > 0.0001f ? cameraForward : cameraPawn.forward;
                Vector3 focus = cameraPawn.position;
                targetPosition = focus + Vector3.up * 1.35f + forward * 0.4f;
                Vector3 lookAt = focus + forward * 6f + Vector3.up * 0.5f;
                targetRotation = Quaternion.LookRotation(lookAt - targetPosition, Vector3.up);
                targetFov = 65f;
            }

            float blend = 1f - Mathf.Exp(-(cameraFollowing ? 16f : 9f) * Time.deltaTime);
            camera.transform.position = Vector3.Lerp(camera.transform.position, targetPosition, blend);
            camera.transform.rotation = Quaternion.Slerp(camera.transform.rotation, targetRotation, blend);

            const float hideDistance = 3f, showDistance = 5f;
            float pawnDistance = cameraPawn != null ? Vector3.Distance(camera.transform.position, cameraPawn.position) : 0f;
            if (cameraFollowing && cameraPawn != null && pawnDistance < hideDistance)
                HideCameraPawn();
            else if (!cameraFollowing && cameraPawn != null && pawnDistance > showDistance)
                RestoreCameraPawn();

            if (cameraPerspective)
            {
                camera.fieldOfView = Mathf.Lerp(camera.fieldOfView, targetFov, blend);
                if (!cameraFollowing &&
                    Vector3.Distance(camera.transform.position, cameraHomePosition) < 0.05f &&
                    Quaternion.Angle(camera.transform.rotation, cameraHomeRotation) < 0.5f)
                {
                    camera.orthographic = cameraHomeOrthographic;
                    camera.orthographicSize = cameraHomeSize;
                    camera.nearClipPlane = cameraHomeNearClip;
                    camera.fieldOfView = cameraHomeFieldOfView;
                    cameraPerspective = false;
                }
            }
            else
            {
                if (camera.orthographic)
                    camera.orthographicSize = Mathf.Lerp(camera.orthographicSize, targetSize, blend);
                camera.fieldOfView = cameraHomeFieldOfView;
            }
        }

        void ConfigurePawnArtwork(Transform pawn, int characterIndex)
        {
            var texture = CharacterPortraitLibrary.GetCharacterArtwork(characterIndex);
            var sharedMaterial = CharacterPortraitLibrary.GetArtworkMaterial();
            if (texture == null || sharedMaterial == null) return;

            foreach (var renderer in pawn.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;

            var visual = GameObject.CreatePrimitive(PrimitiveType.Quad);
            visual.name = "Arte del personaje";
            visual.transform.SetParent(pawn, false);
            visual.transform.localPosition = new Vector3(0f, 0.65f, 0f);
            visual.transform.localScale = new Vector3(1.2f, 1.3f, 1f);
            visual.GetComponent<Collider>().enabled = false;
            var material = new Material(sharedMaterial);
            material.mainTexture = texture;
            var uvRect = CharacterPortraitLibrary.GetArtworkUvRect(texture, 1.2f / 1.3f);
            material.SetVector("_ArtworkUVRect", new Vector4(uvRect.x, uvRect.y, uvRect.width, uvRect.height));
            artworkMaterials.Add(material);
            visual.GetComponent<MeshRenderer>().sharedMaterial = material;
            billboards.Add(visual.transform);
        }

        void OnDestroy()
        {
            foreach (var material in artworkMaterials)
                if (material != null) Destroy(material);
            if (diceOrder != null) diceOrder.Dispose();
            if (diceMove != null) diceMove.Dispose();
            if (orderDiceCamera != null) Destroy(orderDiceCamera.gameObject);
            if (orderDiceTexture != null) { orderDiceTexture.Release(); Destroy(orderDiceTexture); }
            if (phoneServer != null)
            {
                phoneServer.RemoteRoll -= OnRemoteRoll;
                phoneServer.RemotePath -= OnRemotePath;
                phoneServer.RemoteFinish -= OnRemoteFinish;
                if (phoneServer.IsRunning) phoneServer.Detach();
            }
        }

        void AutopilotStep()
        {
            autopilotTimer -= Time.deltaTime;
            if (autopilotTimer > 0f) return;
            autopilotTimer = 0.25f;
            if (orderPending) { orderPending = false; autopilotTimer = 2.5f; Refresh(); return; }
            if (pendingResults) { pendingResults = false; autopilotTimer = 2.5f; Refresh(); return; }
            switch (session.Phase)
            {
                case GamePhase.AwaitingOrderRoll: RollOrderDie(); break;
                case GamePhase.AwaitingMoveRoll: RollDice(); break;
                case GamePhase.AwaitingPathChoice:
                    if (!autopilotLingered) { autopilotLingered = true; autopilotTimer = 2.5f; break; }   // deja ver las opciones
                    autopilotLingered = false;
                    ChoosePath(session.PathOptions[UnityEngine.Random.Range(0, session.PathOptions.Count)]);
                    break;
                case GamePhase.MinigameRunning:
                {
                    if (Time.time - minigameStartedAt < 4f) return;   // deja ver la interfaz unos segundos
                    var round = session.Round;
                    var ids = new List<int>(round.ParticipantIds);
                    foreach (var pid in ids)
                    {
                        var figure = round.FigureOf(pid);
                        for (int y = 0; y < figure.Height; y++)
                            for (int x = 0; x < figure.Width; x++)
                                if (figure.CellAt(x, y) >= 0 && UnityEngine.Random.value < 0.8f) round.TryPaint(pid, x, y, figure.CellAt(x, y));
                    }
                    // En modo por turnos cada jugador debe terminar su propia figura.
                    foreach (var pid in ids) if (!round.IsPlayerDone(pid)) session.PressFinish(pid);
                    break;
                }
                case GamePhase.AwaitingRowSelection:
                    if (stealQueue != null && stealIndex < stealQueue.Count) { autopilotTimer = 2.5f; PickRow(UnityEngine.Random.Range(0, session.Round.Figure.Height)); }
                    break;
            }
        }

        // ---------------- Eventos del nucleo ----------------

        void OnEvent(GameEvent e)
        {
            if (e.Type == GameEventType.PlayerMoved) { moves.Enqueue(e); return; }
            if (e.Type == GameEventType.OrderDetermined) orderPending = true;
            if (e.Type == GameEventType.MinigameFinished) pendingResults = true;
            if (e.Type == GameEventType.GameOver && session != null && session.Aborted) pendingResults = true;
            if (e.Type == GameEventType.MoveRolled)
                lastRoll = names[e.PlayerId] + " " + GameText.FaceText(new MoveFace((MoveFaceKind)e.A, e.B)) + ".";
            var text = Describe(e);
            if (text != null) { log.Add(text); if (log.Count > 9) log.RemoveAt(0); }
        }

        string Describe(GameEvent e)
        {
            switch (e.Type)
            {
                case GameEventType.TurnSkipped: return names[e.PlayerId] + " pierde su turno.";
                case GameEventType.MoveRolled: return names[e.PlayerId] + " " + GameText.FaceText(new MoveFace((MoveFaceKind)e.A, e.B)) + ".";
                case GameEventType.TimePenaltyApplied: return names[e.PlayerId] + ": penalización de " + e.A + " s en su próximo minijuego.";
                case GameEventType.MinigameStarted:
                    return "Minijuego de " + GameText.CategoryName((Category)e.A) + ".";
                case GameEventType.MinigameFinished:
                    return e.A == (int)FinishReason.Timeout ? "Se acabó el tiempo." : names[e.PlayerId] + " terminó el desafío.";
                case GameEventType.EmptyMinigamePenalty:
                    return names[e.PlayerId] + " entregó en blanco: -" + e.A + " px" + (e.Text == "RETROCEDE" ? " y vuelve atrás." : ".");
                case GameEventType.NoWinnerInMinigame: return "Nadie puntuó: no hay robo.";
                case GameEventType.RewardsApplied: return "Filas robadas: " + e.A + ".";
                case GameEventType.PlayerDisqualified: return names[e.PlayerId] + " queda descalificado.";
                default: return null;
            }
        }

        IEnumerator Settle()
        {
            busy = true;
            bool followsPawn = moves.Count > 0;
            if (followsPawn) BeginPawnView();
            while (moves.Count > 0)
            {
                var m = moves.Dequeue();
                yield return MovePawn(m.PlayerId, m.B);
            }
            if (followsPawn) EndPawnView();
            busy = false;
            pendingResults = false;
            Refresh();
        }

        IEnumerator MovePawn(int playerId, int toTile)
        {
            var pawn = pawns[playerId];
            Vector3 a = pawn.position, b = PawnPosition(playerId, toTile);
            Vector3 step = b - a;
            step.y = 0f;
            if (step.sqrMagnitude > 0.0001f) cameraForward = step.normalized;
            FocusCameraPawn(pawn);
            const float duration = 0.28f;
            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                float k = t / duration;
                pawn.position = Vector3.Lerp(a, b, k) + Vector3.up * (Mathf.Sin(k * Mathf.PI) * 0.45f);
                yield return null;
            }
            pawn.position = b;
        }

        Vector3 PawnPosition(int playerId, int tileId)
        {
            int count = session != null ? Mathf.Max(2, session.Players.Count) : 2;
            float angle = (playerId / (float)count) * Mathf.PI * 2f;
            var offset = new Vector3(Mathf.Cos(angle) * 0.42f, 0f, Mathf.Sin(angle) * 0.42f);
            return board.PositionOf(tileId) + offset;
        }

        // ---------------- Pantalla segun la fase ----------------

        void BuildHud()
        {
            var t = canvas.transform;
            hudPanel = MenuWidgets.FramePanel(t, Color.white);
            hudPanel.name = "ListaTripulacion";
            hudPanel.sprite = MenuSprites.Parchment();
            hudPanel.type = Image.Type.Simple;
            UiKit.Place(hudPanel.rectTransform, 0, 1, 0, 1, 18, -310, 360, -12);
            playersText = UiKit.Label(hudPanel.transform, "TRIPULACIÓN", 19, TextAnchor.MiddleCenter, UiKit.Ink);
            MenuWidgets.Abs(playersText.rectTransform, 12, 116, 318, 28);

            bannerPanel = MenuWidgets.FramePanel(t, Color.white);
            bannerPanel.sprite = MenuSprites.WoodWall();
            bannerPanel.type = Image.Type.Simple;
            UiKit.Place(bannerPanel.rectTransform, 0.67f, 1, 0.67f, 1, -230, -80, 230, -8);
            banner = UiKit.Label(t, "", 23, TextAnchor.MiddleCenter, UiKit.Parchment);
            UiKit.Place(banner.rectTransform, 0.67f, 1, 0.67f, 1, -212, -68, 212, -15);

            logPanel = MenuWidgets.FramePanel(t, Color.white);
            logPanel.sprite = MenuSprites.Parchment();
            logPanel.type = Image.Type.Simple;
            UiKit.Place(logPanel.rectTransform, 1, 0, 1, 0, -360, 8, -12, 154);
            logTitle = UiKit.Label(logPanel.transform, "BITÁCORA", 16, TextAnchor.MiddleCenter, UiKit.Wood);
            MenuWidgets.Abs(logTitle.rectTransform, 16, 112, 312, 24);
            logText = UiKit.Label(logPanel.transform, "", 16, TextAnchor.LowerLeft, UiKit.Ink);
            MenuWidgets.Abs(logText.rectTransform, 16, 12, 312, 96);

            actionBar = UiKit.Rect(t, "Acciones");
            UiKit.Place(actionBar, 0.5f, 0, 0.5f, 0, -270, 14, 270, 112);
            var actionPanel = MenuWidgets.FramePanel(actionBar, Color.white);
            actionPanel.sprite = MenuSprites.WoodWall();
            actionPanel.type = Image.Type.Simple;
            actionPanel.raycastTarget = false;
            UiKit.Stretch(actionPanel.rectTransform);
            rollButton = MenuWidgets.FrameButton(actionBar, "TIRAR DADO", 26, RollDice, new Color32(137, 83, 42, 255));
            UiKit.Place((RectTransform)rollButton.transform, 0, 0, 1, 1, 12, 10, -12, -10);
            var rollLabel = rollButton.GetComponentInChildren<Text>();
            rollLabel.resizeTextForBestFit = true;
            rollLabel.resizeTextMinSize = 12;
            rollLabel.resizeTextMaxSize = 26;

            diceResult = UiKit.Label(t, "", 72, TextAnchor.MiddleCenter, UiKit.Gold);
            UiKit.Place(diceResult.rectTransform, 0.12f, 0.58f, 0.88f, 0.78f, 0, 0, 0, 0);
            diceResult.raycastTarget = false;
            diceResult.gameObject.SetActive(false);

            pathPanel = UiKit.Rect(t, "Caminos");
            UiKit.Place(pathPanel, 0.5f, 0, 0.5f, 0, -230, 18, 230, 260);

            exitButton = MenuWidgets.FrameButton(t, "SALIR DEL JUEGO", 18, ConfirmExit, new Color32(0x6E, 0x2A, 0x24, 255));
            UiKit.Place((RectTransform)exitButton.transform, 0, 0, 0, 0, 18, 12, 158, 50);

            modalLayer = UiKit.Rect(t, "Modales");
            UiKit.Stretch(modalLayer);
        }

        void BuildPlayerHud()
        {
            foreach (var player in session.Players)
            {
                var row = new PlayerHudRow();
                var rowRect = UiKit.Rect(hudPanel.transform, "Jugador" + player.Id);
                MenuWidgets.Abs(rowRect, 12, 16 + (session.Players.Count - 1 - player.Id) * 52f, 318, 46);
                row.background = MenuWidgets.FramePanel(rowRect, new Color32(235, 221, 181, 255));
                UiKit.Stretch(row.background.rectTransform);
                row.accent = UiKit.Panel(rowRect, "Acento", colors[player.Id]);
                MenuWidgets.Abs(row.accent.rectTransform, 5, 6, 5, 34);

                var portraitObject = new GameObject("Retrato", typeof(RectTransform), typeof(RawImage));
                portraitObject.transform.SetParent(rowRect, false);
                row.portrait = portraitObject.GetComponent<RawImage>();
                MenuWidgets.Abs(row.portrait.rectTransform, 14, 4, 36, 38);
                var artwork = CharacterPortraitLibrary.GetCharacterArtwork(player.CharacterId);
                if (artwork != null)
                {
                    row.portrait.texture = artwork;
                    row.portrait.material = CharacterPortraitLibrary.GetArtworkMaterial();
                    row.portrait.uvRect = CharacterPortraitLibrary.GetArtworkUvRect(artwork, 0.82f);
                }
                row.portrait.raycastTarget = false;

                row.details = UiKit.Label(rowRect, "", 15, TextAnchor.MiddleLeft, UiKit.Ink);
                MenuWidgets.Abs(row.details.rectTransform, 56, 3, 184, 40);
                var coin = UiKit.Panel(rowRect, "Moneda", UiKit.Gold);
                coin.sprite = MenuSprites.Circle();
                coin.raycastTarget = false;
                MenuWidgets.Abs(coin.rectTransform, 244, 13, 18, 18);
                row.inventory = UiKit.Label(rowRect, "", 14, TextAnchor.MiddleRight, UiKit.Ink);
                MenuWidgets.Abs(row.inventory.rectTransform, 264, 4, 50, 36);
                playerHudRows.Add(row);
            }
        }

        void Refresh()
        {
            if (session == null) return;
            UpdateHud();
            orderRollResult = null;
            UiKit.Clear(modalLayer);
            UiKit.Clear(pathPanel);
            ClearMarkers();
            rollButton.gameObject.SetActive(false);
            actionBar.gameObject.SetActive(false);

            if (session.Phase != GamePhase.MinigameRunning && minigame != null) { minigame.Close(); minigame = null; }

            if (session.Phase == GamePhase.GameOver) { ShowGameOver(); return; }
            if (session.Phase == GamePhase.AwaitingOrderRoll) { ShowOrderRoll(); return; }
            if (orderPending) { ShowOrder(); return; }
            if (pendingResults) { ShowResults(); return; }

            bool phoneDriven = session.Mode == GameMode.Simultaneous;
            switch (session.Phase)
            {
                case GamePhase.AwaitingMoveRoll:
                    // En QR el dado se tira en el móvil; el PC solo anima y muestra el tablero.
                    if (!phoneDriven)
                    {
                        actionBar.gameObject.SetActive(true);
                        rollButton.gameObject.SetActive(true);
                        UiKit.SetLabel(rollButton, "LANZAR EL DADO  ·  ESPACIO");
                    }
                    break;
                case GamePhase.AwaitingPathChoice:
                    if (phoneDriven) ShowPathMarkersOnly(); else ShowPathChoice();
                    break;
                case GamePhase.MinigameRunning:
                    if (minigame == null)
                    {
                        minigame = MinigameView.Create(canvas.transform, session, content, names, colors, OnFinishPressed, UpdateHud);
                        minigameStartedAt = Time.time;
                    }
                    break;
                case GamePhase.AwaitingRowSelection:
                    BeginSteal();
                    break;
            }
        }

        void UpdateHud()
        {
            foreach (var p in session.Players)
            {
                string hex = ColorUtility.ToHtmlStringRGB(colors[p.Id]);
                bool current = session.Phase == GamePhase.AwaitingOrderRoll
                    ? session.CurrentOrderPlayerId == p.Id
                    : session.Phase != GamePhase.MinigameRunning && session.Phase != GamePhase.GameOver &&
                      session.CurrentPlayer != null && session.CurrentPlayer.Id == p.Id;
                var row = playerHudRows[p.Id];
                row.background.color = p.Disqualified
                    ? new Color32(174, 151, 129, 255)
                    : current ? new Color32(255, 241, 184, 255) : new Color32(235, 221, 181, 255);
                string status = p.Disqualified ? " · FUERA" : p.SkipNextTurn ? " · PIERDE TURNO" : p.PendingTimePenalty > 0f ? " · PENALIZACIÓN" : "";
                row.details.text = "<color=#" + hex + "><b>" + p.Name + "</b></color>\n" + characterNames[p.Id] + status;
                row.inventory.text = p.Inventory.Total + " px";
            }
            int visibleLogCount = Mathf.Min(log.Count, 4);
            logText.text = string.Join("\n", log.GetRange(log.Count - visibleLogCount, visibleLogCount).ToArray());
            logPanel.gameObject.SetActive(log.Count > 0);
            if (session.Phase == GamePhase.GameOver) banner.text = "Fin de la partida";
            else if (session.Phase == GamePhase.MinigameRunning && session.Mode == GameMode.Simultaneous)
                banner.text = "Minijuego: todos juegan en su móvil";
            else if (session.Phase == GamePhase.MinigameRunning && session.Round != null)
            {
                int active = session.Round.ActiveTurnPlayerId;
                banner.text = active >= 0 ? "Minijuego: turno de " + names[active] : "Minijuego: todos terminaron";
            }
            else if (session.Phase == GamePhase.AwaitingOrderRoll && session.CurrentOrderPlayerId.HasValue)
                banner.text = "Tirada de salida: turno de " + names[session.CurrentOrderPlayerId.Value];
            else if (session.CurrentPlayer != null) banner.text = "Turno de " + session.CurrentPlayer.Name;
        }

        void ClearMarkers()
        {
            foreach (var m in markers) if (m != null) Destroy(m);
            markers.Clear();
        }

        void ShowPathMarkersOnly()
        {
            foreach (var opt in session.PathOptions)
                if (content.markerPrefab != null)
                {
                    var marker = Instantiate(content.markerPrefab, board.PositionOf(opt) + Vector3.up * 0.9f, Quaternion.identity);
                    markers.Add(marker);
                }
        }

        void ShowPathChoice()
        {
            actionBar.gameObject.SetActive(false);
            var parchment = MenuWidgets.FramePanel(pathPanel, UiKit.Parchment);
            UiKit.Stretch(parchment.rectTransform);
            var title = UiKit.Label(pathPanel, "ELIGE TU CAMINO", 24, TextAnchor.MiddleCenter, UiKit.Ink);
            UiKit.Place(title.rectTransform, 0, 1, 1, 1, 0, -40, 0, 0);
            float y = -52f;
            foreach (var opt in session.PathOptions)
            {
                int id = opt;
                var tile = session.Board.Get(id);
                var cat = session.Config.CategoryByColor[tile.Color];
                var btn = MenuWidgets.FrameButton(pathPanel, "Casilla " + GameText.ColorName(tile.Color) + " (" + GameText.CategoryName(cat) + ")", 20, () => ChoosePath(id), new Color32(113, 69, 39, 255));
                UiKit.Place((RectTransform)btn.transform, 0, 1, 1, 1, 0, y - 48, 0, y);
                y -= 56f;
                if (content.markerPrefab != null)
                {
                    var marker = Instantiate(content.markerPrefab, board.PositionOf(id) + Vector3.up * 0.9f, Quaternion.identity);
                    markers.Add(marker);
                }
            }
        }

        // ---------------- Salida ----------------

        void ConfirmExit()
        {
            UiKit.Clear(modalLayer);
            var box = Modal("¿ABANDONAR EL BARCO?", 620, 300);
            var text = UiKit.Label(box, "Se cerrará la partida y volverás al menú.\nEn modo celular, todos los móviles verán la partida terminada.", 20, TextAnchor.MiddleCenter, UiKit.Ink);
            UiKit.Place(text.rectTransform, 0, 0.35f, 1, 0.85f, 30, 0, -30, 0);
            var yes = MenuWidgets.FrameButton(box, "SÍ, SALIR", 22, ExitGame, new Color32(0x9C, 0x2B, 0x2B, 255));
            UiKit.Place((RectTransform)yes.transform, 0, 0, 0.48f, 0, 36, 18, -6, 76);
            var no = MenuWidgets.FrameButton(box, "SEGUIR JUGANDO", 20, () => UiKit.Clear(modalLayer), new Color32(113, 69, 39, 255));
            UiKit.Place((RectTransform)no.transform, 0.52f, 0, 1, 0, 6, 18, -36, 76);
        }

        void ExitGame()
        {
            if (phoneServer != null && session != null && session.Mode == GameMode.Simultaneous) phoneServer.AbortFromHost();
            SceneManager.LoadScene("Menu");
        }

        // ---------------- Modales ----------------

        RectTransform Modal(string title, float w, float h)
        {
            var dim = UiKit.Panel(modalLayer, "Fondo", new Color(0, 0, 0, 0.55f));
            UiKit.Stretch(dim.rectTransform);
            var box = MenuWidgets.FramePanel(modalLayer, UiKit.Parchment);
            box.name = "Ventana";
            box.sprite = MenuSprites.Parchment();
            box.type = Image.Type.Simple;
            UiKit.Place(box.rectTransform, 0.5f, 0.5f, 0.5f, 0.5f, -w / 2, -h / 2, w / 2, h / 2);
            var head = MenuWidgets.FramePanel(box.transform, UiKit.Wood);
            head.name = "Titulo";
            head.sprite = MenuSprites.WoodWall();
            head.type = Image.Type.Simple;
            UiKit.Place(head.rectTransform, 0, 1, 1, 1, 0, -56, 0, 0);
            var t = UiKit.Label(head.transform, title, 32, TextAnchor.MiddleCenter, UiKit.Parchment);
            UiKit.Stretch(t.rectTransform);
            return box.rectTransform;
        }

        RawImage AddPortrait(Transform parent, int playerId, float x, float y, float w, float h)
        {
            var back = MenuWidgets.FramePanel(parent, Color.Lerp(colors[playerId], UiKit.Parchment, 0.3f));
            MenuWidgets.Abs(back.rectTransform, x, y, w, h);
            var texture = CharacterPortraitLibrary.GetCharacterArtwork(session.GetPlayer(playerId).CharacterId);
            if (texture == null) return null;

            var portraitObject = new GameObject("Retrato" + playerId, typeof(RectTransform), typeof(RawImage));
            portraitObject.transform.SetParent(back.transform, false);
            var portrait = portraitObject.GetComponent<RawImage>();
            UiKit.Place(portrait.rectTransform, 0, 0, 1, 1, 5, 5, -5, -5);
            portrait.texture = texture;
            portrait.material = CharacterPortraitLibrary.GetArtworkMaterial();
            portrait.uvRect = CharacterPortraitLibrary.GetArtworkUvRect(texture, (w - 10f) / (h - 10f));
            portrait.raycastTarget = false;
            return portrait;
        }

        void ShowOrder()
        {
            int count = session.TurnOrder.Count;
            float boxHeight = count > 4 ? 760f : 640f;
            var box = Modal("Orden de turnos", 900, boxHeight);
            var sb = new StringBuilder();
            var rounds = session.OrderResult.Rounds;
            for (int r = 0; r < rounds.Count; r++)
            {
                sb.AppendLine(r == 0 ? "Tirada inicial:" : "Desempate:");
                foreach (var kv in rounds[r]) sb.AppendLine("   " + names[kv.Key] + ": " + kv.Value);
            }
            float panelHeight = boxHeight - 168f;
            var leftPanel = MenuWidgets.FramePanel(box, new Color32(221, 202, 158, 255));
            MenuWidgets.Abs(leftPanel.rectTransform, 22, 88, 392, panelHeight);
            var leftTitle = UiKit.Label(leftPanel.transform, "RESULTADO DE LOS DADOS", 20, TextAnchor.MiddleCenter, UiKit.Wood);
            MenuWidgets.Abs(leftTitle.rectTransform, 10, panelHeight - 54f, 372, 40);
            var left = UiKit.Label(leftPanel.transform, sb.ToString(), count > 4 ? 18 : 22, TextAnchor.UpperLeft, UiKit.Ink);
            MenuWidgets.Abs(left.rectTransform, 18, 30, 356, panelHeight - 126f);

            var rightPanel = MenuWidgets.FramePanel(box, new Color32(221, 202, 158, 255));
            MenuWidgets.Abs(rightPanel.rectTransform, 440, 88, 438, panelHeight);
            var rightTitle = UiKit.Label(rightPanel.transform, "ORDEN DE SALIDA", 22, TextAnchor.MiddleCenter, UiKit.Wood);
            MenuWidgets.Abs(rightTitle.rectTransform, 16, panelHeight - 54f, 406, 40);
            const float rowHeight = 64f, rowSpacing = 8f;
            float rowsTop = panelHeight - 100f;
            for (int i = 0; i < count; i++)
            {
                int id = session.TurnOrder[i];
                float y = rowsTop - rowHeight - i * (rowHeight + rowSpacing);
                var row = MenuWidgets.FramePanel(rightPanel.transform, Color.white);
                MenuWidgets.Abs(row.rectTransform, 16, y, 406, rowHeight);
                var number = UiKit.Label(row.transform, (i + 1).ToString(), 30, TextAnchor.MiddleCenter, UiKit.Gold);
                MenuWidgets.Abs(number.rectTransform, 8, 8, 44, 48);
                var name = UiKit.Label(row.transform, "<color=#" + ColorUtility.ToHtmlStringRGB(colors[id]) + "><b>" + names[id] + "</b></color>\n" + characterNames[id], 19, TextAnchor.MiddleLeft, UiKit.Ink);
                MenuWidgets.Abs(name.rectTransform, 58, 7, 336, 50);
            }
            var go = MenuWidgets.FrameButton(box, "COMENZAR", 26, () => { orderPending = false; Refresh(); }, new Color32(137, 83, 42, 255));
            UiKit.Place((RectTransform)go.transform, 0.5f, 0, 0.5f, 0, -110, 16, 110, 64);
        }

        void ShowOrderRoll()
        {
            var box = Modal("¿QUIÉN COMIENZA?", 900, 640);
            int playerId = session.CurrentOrderPlayerId.Value;
            var historyPanel = MenuWidgets.FramePanel(box, new Color32(221, 202, 158, 255));
            MenuWidgets.Abs(historyPanel.rectTransform, 22, 100, 474, 440);
            var historyTitle = UiKit.Label(historyPanel.transform, "TIRADAS DE SALIDA", 24, TextAnchor.MiddleCenter, UiKit.Wood);
            MenuWidgets.Abs(historyTitle.rectTransform, 18, 386, 438, 38);
            var historyDivider = UiKit.Panel(historyPanel.transform, "Separador", new Color32(175, 125, 62, 255));
            MenuWidgets.Abs(historyDivider.rectTransform, 24, 378, 426, 3);

            var history = new StringBuilder();
            int historyLines = 0;
            for (int round = 0; round < session.OrderResult.Rounds.Count; round++)
            {
                var rolls = session.OrderResult.Rounds[round];
                if (rolls.Count == 0) continue;
                history.AppendLine("<b>" + (round == 0 ? "RONDA INICIAL" : "DESEMPATE") + "</b>");
                historyLines++;
                var ids = new List<int>(rolls.Keys);
                ids.Sort();
                foreach (var id in ids)
                {
                    history.AppendLine("<color=#" + ColorUtility.ToHtmlStringRGB(colors[id]) + ">●</color>  " +
                        names[id] + "   <b>" + rolls[id] + "</b>");
                    historyLines++;
                }
                history.AppendLine();
                historyLines++;
            }
            if (history.Length == 0)
            {
                history.Append("Todavía no hay resultados.\n\nCada jugador lanza una vez para decidir quién empieza.");
                historyLines = 3;
            }
            int historySize = Mathf.Clamp(Mathf.FloorToInt(266f / Mathf.Max(1, historyLines) / 1.18f), 12, 23);
            var historyText = UiKit.Label(historyPanel.transform, history.ToString(), historySize, TextAnchor.UpperLeft, UiKit.Ink);
            historyText.supportRichText = true;
            MenuWidgets.Abs(historyText.rectTransform, 28, 96, 410, 266);

            var tieNote = UiKit.Label(historyPanel.transform,
                "Si hay empate, solo vuelven a lanzar los jugadores empatados.",
                19, TextAnchor.MiddleCenter, UiKit.Wood);
            MenuWidgets.Abs(tieNote.rectTransform, 24, 20, 426, 62);

            var currentPlayer = MenuWidgets.FramePanel(box, Color.Lerp(colors[playerId], UiKit.Parchment, 0.12f));
            MenuWidgets.Abs(currentPlayer.rectTransform, 510, 100, 368, 440);
            var turnLabel = UiKit.Label(currentPlayer.transform, "LE TOCA LANZAR A", 20, TextAnchor.MiddleCenter, Color.white);
            MenuWidgets.Abs(turnLabel.rectTransform, 22, 390, 324, 30);
            var playerName = UiKit.Label(currentPlayer.transform, names[playerId], 31, TextAnchor.MiddleCenter, Color.white);
            MenuWidgets.Abs(playerName.rectTransform, 18, 342, 332, 48);

            var diceFrame = MenuWidgets.FramePanel(currentPlayer.transform, new Color32(42, 27, 22, 255));
            MenuWidgets.Abs(diceFrame.rectTransform, 83, 92, 202, 236);
            if (orderDiceTexture != null)
            {
                var diceGo = new GameObject("DadoOrdenEnVivo", typeof(RectTransform), typeof(RawImage));
                diceGo.transform.SetParent(diceFrame.transform, false);
                var raw = diceGo.GetComponent<RawImage>();
                raw.texture = orderDiceTexture;
                raw.raycastTarget = false;
                UiKit.Place(diceGo.GetComponent<RectTransform>(), 0, 0, 1, 1, 6, 6, -6, -6);
            }
            else AddPortrait(currentPlayer.transform, playerId, 83, 92, 202, 236);

            orderRollResult = UiKit.Label(currentPlayer.transform, "", 22, TextAnchor.MiddleCenter, UiKit.Gold);
            MenuWidgets.Abs(orderRollResult.rectTransform, 18, 52, 332, 36);
            orderRollResult.gameObject.SetActive(false);
            var character = UiKit.Label(currentPlayer.transform, characterNames[playerId], 20, TextAnchor.MiddleCenter, Color.white);
            MenuWidgets.Abs(character.rectTransform, 18, 12, 332, 34);

            var roll = MenuWidgets.FrameButton(box, "LANZAR DADO", 28, RollOrderDie, new Color32(0xD6, 0xA2, 0x39, 255));
            UiKit.Place((RectTransform)roll.transform, 0.5f, 0, 0.5f, 0, -170, 18, 170, 82);
        }

        void ShowResults()
        {
            var ev = session.LastEvaluation;
            var ids = new List<int>(ev.Keys); ids.Sort();
            float boxHeight = ids.Count > 4 ? 760f : 600f;
            var box = Modal("Resultados del minijuego", 920, boxHeight);
            const float rowHeight = 62f, rowSpacing = 8f;
            float rowsTop = boxHeight - 96f;
            for (int i = 0; i < ids.Count; i++)
            {
                int id = ids[i];
                var r = ev[id];
                float y = rowsTop - rowHeight - i * (rowHeight + rowSpacing);
                var row = MenuWidgets.FramePanel(box, new Color32(224, 207, 165, 255));
                MenuWidgets.Abs(row.rectTransform, 28, y, 864, rowHeight);
                var accent = UiKit.Panel(row.transform, "ColorJugador", colors[id]);
                MenuWidgets.Abs(accent.rectTransform, 6, 6, 7, 52);
                AddPortrait(row.transform, id, 18, 6, 48, 52);
                var name = UiKit.Label(row.transform, names[id] + " · " + characterNames[id], 20, TextAnchor.MiddleLeft, UiKit.Ink);
                MenuWidgets.Abs(name.rectTransform, 78, 30, 430, 30);
                var details = UiKit.Label(row.transform, r.Correct + " correctos   ·   " + r.Wrong + " errores   ·   " + r.Missing + " sin pintar", 15, TextAnchor.MiddleLeft, UiKit.Wood);
                MenuWidgets.Abs(details.rectTransform, 78, 3, 500, 22);
                var score = UiKit.Label(row.transform, r.Score.ToString("0.0") + " pts", 27, TextAnchor.MiddleRight, UiKit.Ink);
                MenuWidgets.Abs(score.rectTransform, 620, 9, 220, 46);
            }
            var winnerName = new List<string>();
            foreach (var id in session.RoundWinners) winnerName.Add(names[id]);
            string winnerText = winnerName.Count == 0
                ? "Nadie puntuó en este desafío."
                : (winnerName.Count > 1 ? "EMPATE: " : "GANADOR: ") + string.Join(" · ", winnerName.ToArray());
            var winner = MenuWidgets.FramePanel(box, new Color32(137, 83, 42, 255));
            UiKit.Place(winner.rectTransform, 0, 0, 1, 0, 28, 78, -28, 132);
            var winnerLabel = UiKit.Label(winner.transform, winnerText, 24, TextAnchor.MiddleCenter, UiKit.Parchment);
            UiKit.Stretch(winnerLabel.rectTransform);
            if (session.Mode != GameMode.Simultaneous)
            {
                var go = MenuWidgets.FrameButton(box, "CONTINUAR", 26, () => { pendingResults = false; Refresh(); }, new Color32(137, 83, 42, 255));
                UiKit.Place((RectTransform)go.transform, 0.5f, 0, 0.5f, 0, -110, 16, 110, 64);
            }
        }

        void BeginSteal()
        {
            stealQueue = new List<KeyValuePair<int, int>>();
            selections = new Dictionary<int, IDictionary<int, int>>();
            var winners = new List<int>(session.RoundWinners);
            foreach (var w in winners)
            {
                selections[w] = new Dictionary<int, int>();
                foreach (var o in RowRobbery.Opponents(winners, session.Round)) stealQueue.Add(new KeyValuePair<int, int>(w, o));
            }
            stealIndex = 0;
            if (stealQueue.Count == 0)
            {
                var chosen = selections;
                Act(() => session.ResolveRewards(chosen));
                return;
            }
            ShowSteal();
        }

        void ShowSteal()
        {
            if (stealQueue == null || stealIndex < 0 || stealIndex >= stealQueue.Count)
            {
                Debug.LogError("No hay una selección de robo pendiente para mostrar.");
                return;
            }

            UiKit.Clear(modalLayer);
            var pair = stealQueue[stealIndex];
            var grid = session.Round.GridOf(pair.Value);
            var box = Modal(names[pair.Key] + " roba a " + names[pair.Value], 940, 600);
            var hint = UiKit.Label(box, "Pulsa una fila de " + names[pair.Value] + " para robar sus colores.", 21, TextAnchor.MiddleCenter, UiKit.Ink);
            UiKit.Place(hint.rectTransform, 0, 1, 1, 1, 24, -116, -24, -68);

            var gridFrame = MenuWidgets.FramePanel(box, UiKit.ParchmentDark);
            MenuWidgets.Abs(gridFrame.rectTransform, 24, 24, 380, 420);
            var gridHolder = UiKit.Rect(gridFrame.transform, "Cuadricula");
            UiKit.Place(gridHolder, 0, 0, 1, 1, 10, 10, -10, -10);
            var layout = gridHolder.gameObject.AddComponent<GridLayoutGroup>();
            float cell = Mathf.Floor(Mathf.Min(360f / grid.Width, 400f / grid.Height));
            layout.cellSize = new Vector2(cell - 2f, cell - 2f);
            layout.spacing = new Vector2(1f, 1f);
            layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            layout.constraintCount = grid.Width;
            layout.childAlignment = TextAnchor.UpperLeft;
            for (int y = 0; y < grid.Height; y++)
                for (int x = 0; x < grid.Width; x++)
                {
                    int c = grid.Get(x, y);
                    var img = UiKit.Panel(gridHolder, "c", c >= 0 ? content.palette.entries[c].color : new Color32(0xD8, 0xC9, 0x9A, 255));
                    img.raycastTarget = false;
                }

            var rowsFrame = MenuWidgets.FramePanel(box, UiKit.ParchmentDark);
            MenuWidgets.Abs(rowsFrame.rectTransform, 424, 24, 492, 420);
            var rowsTitle = UiKit.Label(rowsFrame.transform, "ELIGE QUÉ FILA ROBAR", 21, TextAnchor.MiddleCenter, UiKit.Wood);
            MenuWidgets.Abs(rowsTitle.rectTransform, 14, 374, 464, 30);
            float rowHeight = Mathf.Clamp(382f / grid.Height - 3f, 28f, 42f);
            float rowSpacing = Mathf.Min(5f, (382f - rowHeight * grid.Height) / Mathf.Max(1, grid.Height - 1));
            for (int row = 0; row < grid.Height; row++)
            {
                int r = row;
                var counts = grid.RowCounts(row, content.palette.Count);
                var sb = new StringBuilder("Fila " + (row + 1) + ":");
                int total = 0;
                for (int c = 0; c < counts.Length; c++)
                {
                    if (counts[c] <= 0) continue;
                    if (total > 0) sb.Append("  ·");
                    sb.Append("  " + counts[c] + " " + content.palette.entries[c].name.ToLowerInvariant());
                    total += counts[c];
                }
                if (total == 0) sb.Append("  ·  Vacía");
                var fill = total == 0
                    ? new Color32(158, 119, 72, 255)
                    : new Color32(137, 83, 42, 255);
                var btn = MenuWidgets.FrameButton(rowsFrame.transform, sb.ToString(), 15, () => PickRow(r), fill);
                float top = 366f - row * (rowHeight + rowSpacing);
                MenuWidgets.Abs((RectTransform)btn.transform, 10, top - rowHeight, 464, rowHeight);
            }
        }

        void PickRow(int row)
        {
            if (stealQueue == null || stealIndex < 0 || stealIndex >= stealQueue.Count)
            {
                Debug.LogError("Se intentó elegir una fila sin un robo pendiente.");
                return;
            }
            if (row < 0 || row >= session.Round.Figure.Height)
            {
                Debug.LogError("La fila seleccionada está fuera de la cuadrícula: " + row + ".");
                return;
            }

            var pair = stealQueue[stealIndex];
            selections[pair.Key][pair.Value] = row;
            stealIndex++;
            if (stealIndex < stealQueue.Count) { ShowSteal(); return; }
            var chosen = selections;
            Act(() => session.ResolveRewards(chosen));
        }

        void ShowGameOver()
        {
            var box = Modal("Fin de la partida", 780, 460);
            if (session.Aborted)
            {
                var text = UiKit.Label(box, "Un jugador abandonó la partida.\nNo hay ganador.", 30, TextAnchor.MiddleCenter, UiKit.Ink);
                UiKit.Place(text.rectTransform, 0, 0, 1, 1, 24, 110, -24, -80);
                var menuAbort = MenuWidgets.FrameButton(box, "MENÚ", 24, () => SceneManager.LoadScene("Menu"), new Color32(89, 55, 37, 255));
                UiKit.Place((RectTransform)menuAbort.transform, 0.5f, 0, 0.5f, 0, -180, 18, 180, 72);
                return;
            }
            var o = session.Outcome;
            if (o.Kind == OutcomeKind.WinByFinish || o.Kind == OutcomeKind.WinByElimination)
            {
                string winnerMessage = o.Kind == OutcomeKind.WinByFinish
                    ? names[o.WinnerId] + " llegó a la meta."
                    : names[o.WinnerId] + " gana: el resto quedó descalificado.";
                AddPortrait(box, o.WinnerId, 284, 138, 212, 254);
                var name = UiKit.Label(box, names[o.WinnerId] + " · " + characterNames[o.WinnerId], 23, TextAnchor.MiddleCenter, UiKit.Ink);
                MenuWidgets.Abs(name.rectTransform, 140, 96, 500, 35);
                var text = UiKit.Label(box, winnerMessage, 22, TextAnchor.MiddleCenter, UiKit.Wood);
                MenuWidgets.Abs(text.rectTransform, 72, 62, 636, 34);
            }
            else
            {
                var text = UiKit.Label(box, "Todos quedaron descalificados a la vez.\nPartida sin ganador.", 30, TextAnchor.MiddleCenter, UiKit.Ink);
                UiKit.Place(text.rectTransform, 0, 0, 1, 1, 24, 110, -24, -80);
            }
            var again = MenuWidgets.FrameButton(box, "JUGAR DE NUEVO", 24, () => SceneManager.LoadScene(SceneManager.GetActiveScene().name), new Color32(137, 83, 42, 255));
            UiKit.Place((RectTransform)again.transform, 0.5f, 0, 0.5f, 0, -360, 18, -12, 72);
            var menu = MenuWidgets.FrameButton(box, "MENÚ", 24, () => SceneManager.LoadScene("Menu"), new Color32(89, 55, 37, 255));
            UiKit.Place((RectTransform)menu.transform, 0.5f, 0, 0.5f, 0, 12, 18, 360, 72);
        }
    }
}
