using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using RobaColores.Game.Core;
using RobaColores.Game.Network;
using RobaColores.Map;
using static RobaColores.Game.Presentation.MenuWidgets;

namespace RobaColores.Game.Presentation
{
    // Pantalla inicial 16:9; las pantallas secundarias conservan su composicion original de 1393 x 1080.
    public sealed class MenuController : MonoBehaviour
    {
        [SerializeField] GameContent content;
        [Tooltip("Solo pruebas: pantalla con la que arranca (0 principal, 1 seleccion, 2 opciones, 3 personajes, 4 modo, 5 QR, 6 mapa).")]
        [SerializeField] int debugStartScreen;
        [Tooltip("Solo pruebas: elige y confirma automaticamente a todos los jugadores.")]
        [SerializeField] bool debugAutoSelect;
        [Tooltip("Solo pruebas: pulsa COMENZAR automaticamente un par de segundos despues.")]
        [SerializeField] bool debugAutoStart;

        const float DesignW = 1920f, DesignH = 1080f;
        const float LegacyDesignW = 1393f;
        const string GameScene = "Partida";

        RectTransform stage;
        CanvasGroup mainGroup, modeGroup, mapGroup, selectionGroup, optionsGroup, galleryGroup, joinGroup, current;
        CharacterSelection selection;
        CharacterSelectionView selectionView;
        DiceShowcase mainDice;
        RectTransform titleArt;
        bool transitioning, starting;
        float time;

        // Elementos animados del menu principal
        RectTransform titleHolder;
        CanvasGroup titleCanvas, exitCanvas;
        readonly RectTransform[] buttonRects = new RectTransform[3];
        readonly CanvasGroup[] buttonCanvases = new CanvasGroup[3];
        RectTransform diceRect;
        bool usesReferenceMain;
        Button repeatButton;
        Text repeatValueText;

        // Modo, mapa y (si toca) sala de union por QR.
        GameMode selectedMode = GameMode.TurnBased;
        string selectedMapId = "MapaA";
        readonly List<Button> modeButtons = new List<Button>();
        readonly List<Text> modeBadges = new List<Text>();
        readonly List<Button> mapButtons = new List<Button>();
        readonly List<Text> mapBadges = new List<Text>();
        MapPreview mapPreview;
        Text mapDescriptionText, mapNameText, modeSummaryText;
        RawImage qrImage;
        Texture2D qrTexture;
        Text joinUrlText, guestListText;
        Button joinStartButton;
        int lastJoinTick = -1;

        void Awake()
        {
            if (content == null) { Debug.LogError("MenuController necesita el asset GameContent."); enabled = false; return; }
            if (content.settings == null || content.settings.minPlayers < 2 || content.settings.maxPlayers > 6 ||
                content.settings.minPlayers > content.settings.maxPlayers)
            {
                Debug.LogError("GameSettings debe permitir una cantidad de entre dos y seis jugadores.", this);
                enabled = false;
                return;
            }
            UiKit.Font = content.uiFont;
            UiKit.EnsureEventSystem();
            Time.timeScale = 1f;
            SessionSetup.Clear();
            var phone = EnsurePhoneServer();
            if (phone.IsRunning) phone.StopServer();

            var canvas = UiKit.CreateCanvas("MenuCanvas", 0, new Vector2(1920, 1080));
            canvas.GetComponent<CanvasScaler>().matchWidthOrHeight = 1f;
            var wood = UiKit.Panel(canvas.transform, "Fondo", new Color32(0x3B, 0x24, 0x10, 255));
            wood.sprite = MenuSprites.WoodWall();
            wood.type = Image.Type.Simple;
            UiKit.Stretch(wood.rectTransform);

            stage = UiKit.Rect(canvas.transform, "Escenario");
            stage.anchorMin = stage.anchorMax = new Vector2(0.5f, 0.5f);
            stage.sizeDelta = new Vector2(DesignW, DesignH);
            stage.anchoredPosition = Vector2.zero;
            stage.gameObject.AddComponent<StageFitter>();

            var legacyBackdrop = UiKit.Rect(stage, "FondoPantallasSecundarias");
            legacyBackdrop.anchorMin = legacyBackdrop.anchorMax = new Vector2(0.5f, 0.5f);
            legacyBackdrop.sizeDelta = new Vector2(LegacyDesignW, DesignH);
            var shadow = UiKit.Panel(legacyBackdrop, "Sombra", new Color(0f, 0f, 0f, 0.46f));
            shadow.sprite = MenuSprites.Parchment();
            shadow.raycastTarget = false;
            UiKit.Place(shadow.rectTransform, 0, 0, 1, 1, -4, -26, 24, 4);
            var paper = UiKit.Panel(legacyBackdrop, "Pergamino", Color.white);
            paper.sprite = MenuSprites.Parchment();
            paper.raycastTarget = false;
            UiKit.Stretch(paper.rectTransform);

            selection = new CharacterSelection(content.settings.minPlayers, content.characters.Count, content.settings.allowRepeatedCharacters);
            if (!content.settings.allowRepeatedCharacters && content.characters.Count < content.settings.maxPlayers)
                Debug.LogError("Hay menos personajes (" + content.characters.Count + ") que jugadores (" + content.settings.maxPlayers + ") y no se permite repetir: no se podra empezar.");

            BuildMain();
            BuildMode();
            BuildMap();
            BuildSelection();
            BuildOptions();
            BuildGallery();
            BuildJoin();
        }

        void Start()
        {
            if (!enabled) return;
            if (debugAutoSelect) AutoSelectAll();
            switch (debugStartScreen)
            {
                case 1: ShowImmediately(selectionGroup); break;
                case 2: ShowImmediately(optionsGroup); break;
                case 3: ShowImmediately(galleryGroup); break;
                case 4: ShowImmediately(modeGroup); break;
                case 5: OpenJoin(); break;
                case 6: ShowImmediately(mapGroup); break;
                default: mainGroup.gameObject.SetActive(true); current = mainGroup; StartCoroutine(EnterMain()); break;
            }
            if (debugAutoStart) StartCoroutine(AutoStart());
        }

        void ShowImmediately(CanvasGroup group)
        {
            mainGroup.gameObject.SetActive(false);
            group.gameObject.SetActive(true);
            group.alpha = 1f;
            current = group;
        }

        void AutoSelectAll()
        {
            for (int i = 0; i < selection.SlotCount; i++) { selection.Cycle(i, 1); selection.Confirm(i); }
            if (selectionView != null) selectionView.Refresh();
        }

        IEnumerator AutoStart()
        {
            yield return new WaitForSecondsRealtime(2f);
            RequestStart();
        }

        // ---------------- Estructura ----------------

        RectTransform Group(string name, out CanvasGroup group, bool useLegacyLayout = false)
        {
            var rt = UiKit.Rect(stage, name);
            UiKit.Stretch(rt);
            group = rt.gameObject.AddComponent<CanvasGroup>();
            rt.gameObject.SetActive(false);
            if (!useLegacyLayout) return rt;

            var contentRoot = UiKit.Rect(rt, "Contenido");
            contentRoot.anchorMin = contentRoot.anchorMax = new Vector2(0.5f, 0.5f);
            contentRoot.sizeDelta = new Vector2(LegacyDesignW, DesignH);
            return contentRoot;
        }

        // Transicion entre pantallas: la actual se desvanece, la nueva aparece subiendo un poco. No bloquea la navegacion.
        void GoTo(CanvasGroup next, Action onShown = null)
        {
            if (transitioning || next == current || starting) return;
            StartCoroutine(Transition(next, onShown));
        }

        IEnumerator Transition(CanvasGroup next, Action onShown)
        {
            transitioning = true;
            var from = current;
            if (from != null)
            {
                from.interactable = false;
                yield return UiAnim.Fade(from, from.alpha, 0f, 0.16f);
                from.gameObject.SetActive(false);
            }
            next.gameObject.SetActive(true);
            next.alpha = 0f;
            next.interactable = true;
            var rt = (RectTransform)next.transform;
            yield return UiAnim.Run(0.26f, k =>
            {
                if (next == null) return;
                next.alpha = k;
                rt.anchoredPosition = new Vector2(0f, (1f - k) * -28f);
            }, UiAnim.OutCubic);
            rt.anchoredPosition = Vector2.zero;
            next.alpha = 1f;
            current = next;
            transitioning = false;
            if (onShown != null) onShown();
        }

        // ---------------- Principal ----------------

        void BuildMain()
        {
            var art = content.menuArt;
            bool useReferenceMain = art != null && art.mainMenuBackground != null;
            var g = Group("Principal", out mainGroup, !useReferenceMain);
            if (useReferenceMain)
            {
                usesReferenceMain = true;
                var backgroundObject = new GameObject("DisenoPantallaInicial", typeof(RectTransform), typeof(RawImage));
                backgroundObject.transform.SetParent(g, false);
                var background = backgroundObject.GetComponent<RawImage>();
                background.texture = art.mainMenuBackground;
                background.raycastTarget = false;
                Abs(background.rectTransform, 0, 0, DesignW, DesignH);

                AddArtworkButton(g, "Jugar", 1310, 718, 330, 90, () => GoTo(modeGroup));
                AddArtworkButton(g, "Opciones", 1310, 615, 330, 90, () => GoTo(optionsGroup));
                AddArtworkButton(g, "Personalizar", 1310, 510, 330, 90, () => GoTo(galleryGroup));
                AddArtworkButton(g, "Salir", 315, 18, 280, 95, Quit);
                return;
            }

            titleHolder = UiKit.Rect(g, "TituloContenedor");
            UiKit.Stretch(titleHolder);
            titleCanvas = titleHolder.gameObject.AddComponent<CanvasGroup>();
            titleCanvas.blocksRaycasts = false;
            if (art != null && art.titleArt != null)
            {
                var img = UiKit.Panel(titleHolder, "Arte", Color.white);
                img.sprite = art.titleArt;
                img.preserveAspect = true;
                img.raycastTarget = false;
                img.rectTransform.pivot = new Vector2(0.5f, 0f);   // antes de colocar: cambiar el pivote despues desplaza el rectangulo
                Abs(img.rectTransform, 54, 300, 610, 700);
                titleArt = img.rectTransform;
            }
            else
            {
                var t = UiKit.Label(titleHolder, "ROBA\nCOLORES", 170, TextAnchor.MiddleLeft, UiKit.Ink);
                Abs(t.rectTransform, 70, 300, 900, 600);
            }

            var heroTexture = CharacterPortraitLibrary.GetCharacterArtwork(3);
            var heroGlow = UiKit.Panel(titleHolder, "ResplandorCapitan", new Color32(235, 182, 91, 48));
            heroGlow.sprite = MenuSprites.Circle();
            heroGlow.raycastTarget = false;
            Abs(heroGlow.rectTransform, 505, 120, 470, 730);
            if (heroTexture != null && CharacterPortraitLibrary.GetArtworkMaterial() != null)
            {
                var heroObject = new GameObject("CapitanDeLaTripulacion", typeof(RectTransform), typeof(RawImage));
                heroObject.transform.SetParent(titleHolder, false);
                var hero = heroObject.GetComponent<RawImage>();
                hero.texture = heroTexture;
                hero.material = CharacterPortraitLibrary.GetArtworkMaterial();
                hero.uvRect = CharacterPortraitLibrary.GetArtworkUvRect(heroTexture, 0.58f);
                hero.raycastTarget = false;
                Abs(hero.rectTransform, 495, 105, 500, 835);
            }

            string[] labels = { "JUGAR", "OPCIONES", "PERSONALIZAR" };
            float[] centerY = { 764f, 658f, 560f };
            Sprite[] icons = { art != null ? art.swordIcon : null, art != null ? art.compassIcon : null, art != null ? art.chestIcon : null };
            Action[] actions = { () => GoTo(modeGroup), () => GoTo(optionsGroup), () => GoTo(galleryGroup) };
            for (int i = 0; i < 3; i++)
            {
                var holder = UiKit.Rect(g, "Entrada" + labels[i]);
                UiKit.Stretch(holder);
                var cg = holder.gameObject.AddComponent<CanvasGroup>();
                buttonRects[i] = holder;
                buttonCanvases[i] = cg;

                var button = FrameButton(holder, labels[i], 54, actions[i]);
                Abs((RectTransform)button.transform, 1065, centerY[i] - 37f, 280, 74);

                if (icons[i] != null)
                {
                    var icon = UiKit.Panel(holder, "Icono", Color.white);
                    icon.sprite = icons[i];
                    icon.preserveAspect = true;
                    icon.raycastTarget = false;
                    Abs(icon.rectTransform, 985, centerY[i] - 40f, 80, 80);
                    button.GetComponent<ButtonFeedback>().wiggle = icon.rectTransform;
                }
            }

            // SALIDA: aspa y texto, abajo a la izquierda.
            var exitHolder = UiKit.Rect(g, "Salida");
            UiKit.Stretch(exitHolder);
            exitCanvas = exitHolder.gameObject.AddComponent<CanvasGroup>();
            var exit = UiKit.Panel(exitHolder, "BotonSalida", new Color(0.35f, 0.22f, 0.1f, 0f));
            var exitButton = exit.gameObject.AddComponent<Button>();
            exitButton.transition = Selectable.Transition.None;
            exitButton.targetGraphic = exit;
            exitButton.onClick.AddListener(Quit);
            Abs(exit.rectTransform, 40, 22, 300, 92);
            var fb = exit.gameObject.AddComponent<ButtonFeedback>();
            fb.target = exit;
            fb.normal = new Color(0.35f, 0.22f, 0.1f, 0f);
            fb.hover = new Color(0.35f, 0.22f, 0.1f, 0.22f);
            fb.pressed = new Color(0.35f, 0.22f, 0.1f, 0.38f);
            fb.hoverScale = 1.05f;
            DrawCross(exit.rectTransform, new Vector2(62, 46), 62, 11, UiKit.Ink);
            var exitLabel = UiKit.Label(exit.transform, "SALIDA", 52, TextAnchor.MiddleLeft, UiKit.Ink);
            Abs(exitLabel.rectTransform, 118, 8, 180, 76);

            // Presentacion de los dados (decorativa y repetible).
            mainDice = DiceShowcase.Create(g, art, 120f, true);
            diceRect = (RectTransform)mainDice.transform;
            diceRect.anchoredPosition = new Vector2(1002f, 20f);
        }

        static void AddArtworkButton(Transform parent, string name, float x, float y, float width, float height, Action action)
        {
            var image = UiKit.Panel(parent, name, new Color(1f, 1f, 1f, 0f));
            var button = image.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.targetGraphic = image;
            button.onClick.AddListener(() => action());
            Abs(image.rectTransform, x, y, width, height);
        }

        IEnumerator EnterMain()
        {
            if (usesReferenceMain)
            {
                mainGroup.alpha = 0f;
                yield return UiAnim.Fade(mainGroup, 0f, 1f, 0.4f);
                yield break;
            }

            titleCanvas.alpha = 0f;
            foreach (var cg in buttonCanvases) cg.alpha = 0f;
            exitCanvas.alpha = 0f;
            diceRect.localScale = Vector3.zero;
            mainDice.AutoRoll = false;

            StartCoroutine(UiAnim.Fade(titleCanvas, 0f, 1f, 0.9f, 0.1f));
            StartCoroutine(UiAnim.Slide(titleHolder, new Vector2(-70f, 0f), Vector2.zero, 0.9f, 0.1f));
            for (int i = 0; i < 3; i++)
            {
                float delay = 0.5f + 0.12f * i;
                StartCoroutine(UiAnim.Fade(buttonCanvases[i], 0f, 1f, 0.4f, delay));
                StartCoroutine(UiAnim.Slide(buttonRects[i], new Vector2(110f, 0f), Vector2.zero, 0.45f, delay));
            }
            StartCoroutine(UiAnim.Fade(exitCanvas, 0f, 1f, 0.5f, 1.0f));
            StartCoroutine(UiAnim.Pop(diceRect, 0.55f, 1.0f));
            yield return new WaitForSecondsRealtime(1.25f);
            mainDice.RollAll();
            mainDice.AutoRoll = true;
        }

        void Update()
        {
            time += Time.unscaledDeltaTime;
            if (joinGroup != null && joinGroup.gameObject.activeInHierarchy && (int)(time * 4f) != lastJoinTick)
            {
                lastJoinTick = (int)(time * 4f);
                RefreshJoin();
            }
            // Movimiento sutil del arte del titulo (respiracion y balanceo).
            if (titleArt != null && mainGroup != null && mainGroup.gameObject.activeInHierarchy)
            {
                float s = 1f + 0.006f * Mathf.Sin(time * 0.9f);
                titleArt.localScale = new Vector3(s, s, 1f);
                titleArt.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(time * 0.55f) * 0.35f);
            }
        }

        void OnDestroy()
        {
            if (qrTexture != null) Destroy(qrTexture);
            if (mapPreview != null) mapPreview.Dispose();
        }

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        // ---------------- Modo y mapa ----------------

        // Paso 1: el modo se elige en su propia pantalla (computadora o celulares).
        void BuildMode()
        {
            var g = Group("ModoDeJuego", out modeGroup, true);
            AddWoodBackdrop(g);
            Header(g, "ELEGÍ TU RUMBO");

            // Cartela de madera oscura y brújula: la pantalla deja de ser un fondo plano.
            var banner = FramePanel(g, new Color32(24, 15, 12, 214));
            Abs(banner.rectTransform, 54, 688, 1285, 184);
            var compass = UiKit.Panel(banner.transform, "Brujula", Color.white);
            if (content.menuArt != null) compass.sprite = content.menuArt.compassIcon;
            compass.preserveAspect = true;
            compass.raycastTarget = false;
            Abs(compass.rectTransform, 18, 38, 108, 108);
            var step = UiKit.Label(banner.transform, "PASO 1 DE 2", 22, TextAnchor.MiddleLeft, UiKit.Gold);
            Abs(step.rectTransform, 150, 124, 400, 34);
            var title = UiKit.Label(banner.transform, "¿JUEGAN EN EL COMPUTADOR O EN EL CELULAR?", 36, TextAnchor.MiddleLeft, UiKit.Parchment);
            Abs(title.rectTransform, 150, 64, 1100, 56);
            var hint = UiKit.Label(banner.transform, "Elige cómo se une la tripulación. Después elegiremos la isla.", 22, TextAnchor.MiddleLeft, UiKit.ParchmentDark);
            Abs(hint.rectTransform, 150, 18, 1100, 40);

            var turn = ModeCard(g, 0, "EN EL COMPUTADOR", "POR TURNOS",
                "Hasta 6 jugadores compartiendo pantalla. Cada uno pinta su propia figura del mismo reto y roba filas al terminar.",
                content.menuArt != null ? content.menuArt.swordIcon : null, () => ChooseMode(GameMode.TurnBased),
                120, 300, 540, 366);
            var live = ModeCard(g, 1, "EN EL CELULAR", "SIMULTÁNEO · QR",
                "Hasta 4 móviles con la misma figura en pantalla. Gana quien termina primero dentro del tiempo.",
                content.menuArt != null ? content.menuArt.compassIcon : null, () => ChooseMode(GameMode.Simultaneous),
                733, 300, 540, 366);
            modeButtons.Add(turn); modeButtons.Add(live);

            StepStrip(g, 1);
            modeSummaryText = UiKit.Label(g, "", 20, TextAnchor.MiddleRight, UiKit.Parchment);
            Abs(modeSummaryText.rectTransform, 470, 66, 430, 48);
            var next = FrameButton(g, "CONTINUAR AL MAPA  →", 34, () => GoTo(mapGroup), new Color32(63, 117, 59, 255));
            Abs((RectTransform)next.transform, 930, 48, 360, 82);
            BackButton(g);
            RefreshModeButtons();
        }

        Button ModeCard(Transform parent, int index, string kicker, string title, string body, Sprite icon, Action onClick,
            float x, float y, float w, float h)
        {
            var shadow = UiKit.Panel(parent, "SombraTarjeta", new Color(0f, 0f, 0f, 0.34f));
            shadow.sprite = MenuSprites.Frame();
            shadow.type = Image.Type.Sliced;
            shadow.raycastTarget = false;
            Abs(shadow.rectTransform, x + 8f, y - 8f, w, h);

            var card = FrameButton(parent, "", 20, onClick, new Color32(88, 52, 34, 255));
            Abs((RectTransform)card.transform, x, y, w, h);
            var fb = card.GetComponent<ButtonFeedback>();
            if (fb != null) fb.textNormal = UiKit.Parchment;

            var ribbon = FramePanel(card.transform, index == 0 ? new Color32(214, 158, 57, 255) : new Color32(70, 133, 116, 255));
            Abs(ribbon.rectTransform, 430, 322, 88, 30);
            ribbon.raycastTarget = false;
            var ribbonText = UiKit.Label(ribbon.transform, index == 0 ? "PC" : "QR", 17, TextAnchor.MiddleCenter, UiKit.Ink);
            UiKit.Stretch(ribbonText.rectTransform);

            var medallion = UiKit.Panel(card.transform, "Sello", index == 0 ? UiKit.Gold : new Color32(117, 210, 187, 255));
            medallion.sprite = MenuSprites.Circle();
            medallion.raycastTarget = false;
            Abs(medallion.rectTransform, 210, 214, 120, 120);
            if (icon != null)
            {
                var img = UiKit.Panel(medallion.transform, "Icono", Color.white);
                img.sprite = icon;
                img.preserveAspect = true;
                img.raycastTarget = false;
                Abs(img.rectTransform, 14, 20, 92, 80);
            }
            var k = UiKit.Label(card.transform, kicker, 20, TextAnchor.MiddleCenter, UiKit.Gold);
            Abs(k.rectTransform, 30, 184, 480, 32);
            var t = UiKit.Label(card.transform, title, 32, TextAnchor.MiddleCenter, UiKit.Parchment);
            Abs(t.rectTransform, 30, 132, 480, 54);
            var d = UiKit.Label(card.transform, body, 18, TextAnchor.UpperCenter, UiKit.ParchmentDark);
            Abs(d.rectTransform, 46, 48, 448, 82);
            var pick = UiKit.Label(card.transform, index == 0 ? "TABLERO COMPARTIDO" : "SALA QR · 4 MÓVILES", 15, TextAnchor.MiddleCenter, UiKit.Gold);
            Abs(pick.rectTransform, 30, 14, 480, 28);
            var badge = UiKit.Label(card.transform, "", 18, TextAnchor.MiddleCenter, UiKit.Gold);
            Abs(badge.rectTransform, 330, 324, 92, 26);
            modeBadges.Add(badge);
            return card;
        }

        // Indicador de los dos pasos del asistente (modo -> isla).
        void StepStrip(Transform parent, int active)
        {
            var strip = FramePanel(parent, new Color32(20, 13, 10, 198));
            Abs(strip.rectTransform, 430, 158, 530, 76);
            string[] captions = { "1 · RUMBO", "2 · ISLA" };
            for (int i = 0; i < 2; i++)
            {
                var pip = UiKit.Panel(strip.transform, "Paso" + (i + 1), i == active - 1 ? UiKit.Gold : new Color32(92, 70, 52, 255));
                pip.sprite = MenuSprites.Circle();
                pip.raycastTarget = false;
                Abs(pip.rectTransform, 18 + i * 262f, 15, 44, 44);
                var label = UiKit.Label(pip.transform, captions[i], 15, TextAnchor.MiddleCenter, UiKit.Ink);
                UiKit.Stretch(label.rectTransform);
                var text = UiKit.Label(strip.transform, i == active - 1 ? "ESTÁS AQUÍ" : "SIGUIENTE", 15,
                    TextAnchor.MiddleLeft, i == active - 1 ? UiKit.Gold : UiKit.ParchmentDark);
                Abs(text.rectTransform, 68 + i * 262f, 22, 180, 32);
            }
        }

        // Paso 2: mapa con vista previa real del prefab seleccionado.
        void BuildMap()
        {
            var g = Group("MapaYVistaPrevia", out mapGroup, true);
            AddWoodBackdrop(g);
            Header(g, "ELIGE LA ISLA");

            var banner = FramePanel(g, new Color32(24, 15, 12, 214));
            Abs(banner.rectTransform, 54, 712, 1285, 160);
            var compass = UiKit.Panel(banner.transform, "Brujula", Color.white);
            if (content.menuArt != null) compass.sprite = content.menuArt.compassIcon;
            compass.preserveAspect = true;
            compass.raycastTarget = false;
            Abs(compass.rectTransform, 18, 26, 108, 108);
            var step = UiKit.Label(banner.transform, "PASO 2 DE 2", 22, TextAnchor.MiddleLeft, UiKit.Gold);
            Abs(step.rectTransform, 150, 104, 400, 32);
            var title = UiKit.Label(banner.transform, "¿A DÓNDE ZARPAMOS?", 38, TextAnchor.MiddleLeft, UiKit.Parchment);
            Abs(title.rectTransform, 150, 50, 1100, 52);
            var hint = UiKit.Label(banner.transform, "Cuatro islas, las mismas casillas y retos: cambia el terreno y la forma del camino.", 20,
                TextAnchor.MiddleLeft, UiKit.ParchmentDark);
            Abs(hint.rectTransform, 150, 12, 1100, 34);

            var maps = MapCatalog.All;
            for (int i = 0; i < maps.Count && i < 4; i++)
                mapButtons.Add(MapCard(g, maps[i], i, 120 + (i % 2) * 310f, 490 - (i / 2) * 240f));

            var frame = MenuWidgets.FramePanel(g, new Color32(232, 216, 171, 255));
            Abs(frame.rectTransform, 770, 280, 520, 400);
            var previewGo = new GameObject("VistaPrevia", typeof(RectTransform), typeof(RawImage));
            previewGo.transform.SetParent(frame.transform, false);
            var preview = previewGo.GetComponent<RawImage>();
            // La RenderTexture del preview es 512x384 (4:3): el rectangulo respeta esa proporcion.
            Abs(previewGo.GetComponent<RectTransform>(), 16, 17, 488, 366);
            mapPreview = new MapPreview(preview);

            var previewTitle = UiKit.Label(g, "VISTA DEL TABLERO", 22, TextAnchor.MiddleCenter, UiKit.Gold);
            Abs(previewTitle.rectTransform, 770, 690, 520, 34);
            mapNameText = UiKit.Label(g, "", 30, TextAnchor.MiddleCenter, UiKit.Parchment);
            Abs(mapNameText.rectTransform, 770, 206, 520, 54);
            mapDescriptionText = UiKit.Label(g, "", 19, TextAnchor.UpperCenter, UiKit.ParchmentDark);
            Abs(mapDescriptionText.rectTransform, 780, 138, 500, 66);

            var next = FrameButton(g, "COMENZAR  →", 36, ContinueSetup, new Color32(63, 117, 59, 255));
            Abs((RectTransform)next.transform, 930, 48, 360, 82);
            var back = FrameButton(g, "VOLVER AL MODO", 26, () => GoTo(modeGroup, () => RefreshModeButtons()), new Color32(143, 87, 47, 255));
            Abs((RectTransform)back.transform, 54, 48, 300, 78);
            RefreshMapButtons();
        }

        Button MapCard(Transform parent, MapDefinition def, int index, float x, float y)
        {
            const float w = 290f, h = 210f;
            var accent = Color.white;
            if (!ColorUtility.TryParseHtmlString(def.Accent, out accent)) accent = UiKit.Gold;
            var shadow = UiKit.Panel(parent, "SombraIsla", new Color(0f, 0f, 0f, 0.34f));
            shadow.sprite = MenuSprites.Frame();
            shadow.type = Image.Type.Sliced;
            shadow.raycastTarget = false;
            Abs(shadow.rectTransform, x + 8f, y - 8f, w, h);

            var card = FrameButton(parent, "", 20, () => SelectMap(def.Id), new Color32(88, 52, 34, 255));
            Abs((RectTransform)card.transform, x, y, w, h);
            var stripe = UiKit.Panel(card.transform, "Franja", accent);
            Abs(stripe.rectTransform, 0, h - 34f, w, 34f);
            stripe.raycastTarget = false;
            var medallion = UiKit.Panel(card.transform, "Sello", accent);
            medallion.sprite = MenuSprites.Circle();
            Abs(medallion.rectTransform, 16, 116, 70, 70);
            medallion.raycastTarget = false;
            var num = UiKit.Label(medallion.transform, (index + 1).ToString(), 26, TextAnchor.MiddleCenter, UiKit.Ink);
            UiKit.Stretch(num.rectTransform);
            var name = UiKit.Label(card.transform, def.Name.ToUpperInvariant(), 23, TextAnchor.MiddleLeft, UiKit.Parchment);
            Abs(name.rectTransform, 96, 128, 180, 54);
            var sub = UiKit.Label(card.transform, def.Subtitle, 16, TextAnchor.MiddleLeft, UiKit.ParchmentDark);
            Abs(sub.rectTransform, 18, 82, 254, 32);
            var ruta = UiKit.Label(card.transform, "6 RUTAS IGUALES", 14, TextAnchor.MiddleLeft, UiKit.Gold);
            Abs(ruta.rectTransform, 18, 50, 254, 26);
            var badge = UiKit.Label(card.transform, "", 16, TextAnchor.MiddleCenter, UiKit.Gold);
            Abs(badge.rectTransform, 18, 14, 254, 30);
            mapBadges.Add(badge);
            return card;
        }

        void ChooseMode(GameMode mode)
        {
            selectedMode = mode;
            // El modo por telefono admite cuatro jugadores como maximo.
            selection.SetSlotCount(mode == GameMode.Simultaneous ? 4 : content.settings.maxPlayers);
            if (selectionView != null) selectionView.Refresh();
            RefreshModeButtons();
        }

        void SelectMap(string id)
        {
            selectedMapId = id;
            RefreshMapButtons();
            if (mapPreview != null) mapPreview.Show(id);
        }

        static void SetButtonTone(Button b, Color color)
        {
            if (b == null) return;
            var img = b.GetComponent<Image>();
            if (img != null) img.color = color;
            var fb = b.GetComponent<ButtonFeedback>();
            if (fb != null)
            {
                fb.normal = color;
                fb.hover = Color.Lerp(color, Color.white, 0.35f);
                fb.pressed = new Color(color.r * 0.8f, color.g * 0.8f, color.b * 0.8f, 1f);
            }
        }

        void RefreshModeButtons()
        {
            for (int i = 0; i < modeButtons.Count; i++)
            {
                bool on = i == 0 ? selectedMode == GameMode.TurnBased : selectedMode == GameMode.Simultaneous;
                SetButtonTone(modeButtons[i], on ? new Color32(177, 119, 51, 255) : new Color32(88, 52, 34, 255));
                if (i < modeBadges.Count && modeBadges[i] != null)
                {
                    modeBadges[i].text = on ? "ELEGIDO" : "ELEGIR";
                    modeBadges[i].color = on ? UiKit.Gold : UiKit.ParchmentDark;
                }
            }
            if (modeSummaryText != null)
                modeSummaryText.text = selectedMode == GameMode.TurnBased
                    ? "RUMBO ELEGIDO: POR TURNOS · PC"
                    : "RUMBO ELEGIDO: SIMULTÁNEO · QR";
        }

        void RefreshMapButtons()
        {
            for (int i = 0; i < mapButtons.Count && i < MapCatalog.All.Count; i++)
            {
                var def = MapCatalog.All[i];
                var accent = Color.white;
                if (!ColorUtility.TryParseHtmlString(def.Accent, out accent)) accent = UiKit.Gold;
                var wood = new Color32(88, 52, 34, 255);
                bool chosen = def.Id == selectedMapId;
                SetButtonTone(mapButtons[i], chosen ? Color.Lerp(wood, accent, 0.5f) : wood);
                if (i < mapBadges.Count && mapBadges[i] != null)
                {
                    mapBadges[i].text = chosen ? "ISLA ELEGIDA" : "VER EN LA VISTA";
                    mapBadges[i].color = chosen ? UiKit.Gold : UiKit.ParchmentDark;
                }
            }
            var current = MapCatalog.Get(selectedMapId);
            if (mapDescriptionText != null) mapDescriptionText.text = current != null ? current.Description : "";
            if (mapNameText != null) mapNameText.text = current != null ? current.Name.ToUpperInvariant() : "";
            if (mapPreview != null && mapPreview.CurrentId != selectedMapId) mapPreview.Show(selectedMapId);
        }

        void ContinueSetup()
        {
            if (selectedMode == GameMode.Simultaneous) OpenJoin();
            else GoTo(selectionGroup);
        }

        // ---------------- Union por QR ----------------

        void BuildJoin()
        {
            var g = Group("UnionQR", out joinGroup, true);
            AddWoodBackdrop(g);
            Header(g, "JUEGA CON TU MÓVIL");

            var panel = FramePanel(g, new Color32(24, 29, 47, 240));
            Abs(panel.rectTransform, 90, 150, 550, 640);
            var qrHolder = new GameObject("CodigoQR", typeof(RectTransform), typeof(RawImage));
            qrHolder.transform.SetParent(panel.transform, false);
            qrImage = qrHolder.GetComponent<RawImage>();
            qrImage.raycastTarget = false;
            Abs(qrImage.rectTransform, 58, 190, 434, 434);
            joinUrlText = UiKit.Label(panel.transform, "", 18, TextAnchor.MiddleCenter, UiKit.Parchment);
            Abs(joinUrlText.rectTransform, 24, 34, 502, 90);

            var info = FramePanel(g, new Color32(235, 221, 181, 255));
            Abs(info.rectTransform, 680, 370, 620, 420);
            var help = UiKit.Label(info.transform,
                "1. Conecta el móvil a la misma WiFi.\n2. Escanea el código con la cámara.\n3. Escribe tu nombre y elige personaje.\n\nLos jugadores aparecen aquí en orden de llegada. Ese será el turno inicial.",
                23, TextAnchor.UpperLeft, UiKit.Ink);
            Abs(help.rectTransform, 28, 140, 564, 258);
            guestListText = UiKit.Label(info.transform, "", 28, TextAnchor.UpperLeft, UiKit.Wood);
            Abs(guestListText.rectTransform, 28, 24, 564, 120);

            joinStartButton = FrameButton(g, "EMPEZAR PARTIDA", 36, BeginSimultaneous, new Color32(63, 117, 59, 255));
            Abs((RectTransform)joinStartButton.transform, 860, 150, 440, 96);
            joinStartButton.interactable = false;
            var back = FrameButton(g, "VOLVER AL MAPA", 32, () => GoTo(mapGroup), new Color32(143, 87, 47, 255));
            Abs((RectTransform)back.transform, 120, 60, 300, 84);
        }

        // El servidor se crea por codigo para no depender de que este arrastrado en la escena del menu.
        static PhoneSessionServer EnsurePhoneServer()
        {
            var server = PhoneSessionServer.Instance;
            if (server == null)
            {
                var host = new GameObject("ServidorMoviles");
                server = host.AddComponent<PhoneSessionServer>();
            }
            return server;
        }

        void OpenJoin()
        {
            var server = EnsurePhoneServer();
            server.ClearGuests();
            if (!server.IsRunning && !server.StartServer())
            {
                Debug.LogError("No se pudo iniciar el servidor de móviles.");
                return;
            }
            BuildQr(server.Url);
            joinUrlText.text = server.Url;
            RefreshJoin();
            GoTo(joinGroup);
        }

        void BuildQr(string url)
        {
            if (qrTexture != null) { Destroy(qrTexture); qrTexture = null; }
            if (string.IsNullOrEmpty(url) || qrImage == null) return;
            bool[,] modules = QrCodeEncoder.Encode(url, 4);
            int n = modules.GetLength(0);
            qrTexture = new Texture2D(n, n, TextureFormat.RGBA32, false);
            qrTexture.filterMode = FilterMode.Point;
            qrTexture.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                    pixels[(n - 1 - y) * n + x] = modules[y, x] ? new Color32(27, 20, 35, 255) : new Color32(255, 255, 255, 255);
            qrTexture.SetPixels32(pixels);
            qrTexture.Apply(false, false);
            qrImage.texture = qrTexture;
        }

        void RefreshJoin()
        {
            var server = PhoneSessionServer.Instance;
            if (server == null || guestListText == null) return;
            var names = server.GuestNames;
            string text = "";
            for (int i = 0; i < names.Count; i++)
                text += (i + 1) + ". " + names[i] + "\n";
            guestListText.text = names.Count == 0 ? "Esperando jugadores..." : text;
            if (joinStartButton != null) joinStartButton.interactable = names.Count >= 2;
        }

        void BeginSimultaneous()
        {
            var server = PhoneSessionServer.Instance;
            if (server == null || server.JoinedCount < 2) return;
            var names = server.GuestNames;
            var characters = server.GuestCharacters;
            var guests = new List<PlayerSetup>();
            for (int i = 0; i < names.Count && i < 4; i++)
                guests.Add(new PlayerSetup
                {
                    number = i + 1,
                    characterIndex = i < characters.Count ? characters[i] : i,
                    name = names[i]
                });
            try
            {
                SessionSetup.Commit(guests, GameMode.Simultaneous, selectedMapId);
            }
            catch (Exception e)
            {
                Debug.LogError("No se pudo iniciar la partida: " + e.Message);
                return;
            }
            starting = true;
            StartCoroutine(LaunchRoutine(false));
        }

        // ---------------- Seleccion de personajes ----------------

        void BuildSelection()
        {
            bool useLegacyLayout = content.menuArt == null || content.menuArt.playerSelectionBackground == null;
            var g = Group("Seleccion", out selectionGroup, useLegacyLayout);
            selectionView = CharacterSelectionView.Create(g, content, selection, RequestStart,
                () => GoTo(mainGroup, () => { StartCoroutine(EnterMain()); }));
        }

        // Inicio de la partida: valida la seleccion, la guarda en SessionSetup y lanza los dados antes de cargar la escena.
        // "starting" impide pulsar dos veces o crear partidas duplicadas.
        void RequestStart()
        {
            if (starting || transitioning || !selection.CanStart) return;
            try { SessionSetup.Commit(selection, selectedMode, selectedMapId); }
            catch (Exception e)
            {
                Debug.LogError("No se pudo iniciar la partida: " + e.Message);
                return;
            }
            starting = true;
            StartCoroutine(LaunchRoutine());
        }

        IEnumerator LaunchRoutine() { return LaunchRoutine(true); }

        IEnumerator LaunchRoutine(bool showOrderDice)
        {
            var canvasRoot = stage.parent;
            var overlay = UiKit.Panel(canvasRoot, "Lanzamiento", new Color(0.06f, 0.035f, 0.02f, 0f));
            UiKit.Stretch(overlay.rectTransform);       // bloquea cualquier otro clic
            yield return UiAnim.Run(0.3f, k => { if (overlay != null) overlay.color = new Color(0.06f, 0.035f, 0.02f, 0.86f * k); });

            var holder = UiKit.Rect(overlay.transform, "Centro");
            holder.anchorMin = holder.anchorMax = new Vector2(0.5f, 0.5f);
            holder.sizeDelta = new Vector2(600f, 400f);
            if (showOrderDice)
            {
                var dice = DiceShowcase.Create(holder, content.menuArt, 190f, false);
                dice.AutoRoll = false;
                var diceRt = (RectTransform)dice.transform;
                diceRt.anchorMin = diceRt.anchorMax = new Vector2(0.5f, 0.5f);
                diceRt.pivot = new Vector2(0.5f, 0.5f);
                diceRt.anchoredPosition = new Vector2(0f, 30f);
                var label = UiKit.Label(holder, "¿Quién empieza?", 96, TextAnchor.MiddleCenter, UiKit.Gold);
                UiKit.Place(label.rectTransform, 0, 0, 1, 0, 0, -120, 0, -10);
                label.raycastTarget = false;

                bool done = false;
                dice.RollAll(() => done = true);
                while (!done) yield return null;
            }
            else
            {
                var label = UiKit.Label(holder, "¡ Ya estáis dentro !\nEl orden lo marcó la llegada.", 58, TextAnchor.MiddleCenter, UiKit.Gold);
                UiKit.Stretch(label.rectTransform);
                label.raycastTarget = false;
            }
            yield return new WaitForSecondsRealtime(0.45f);

            var op = SceneManager.LoadSceneAsync(GameScene);
            while (op != null && !op.isDone) yield return null;
        }

        // ---------------- Opciones y personajes ----------------

        void BuildOptions()
        {
            var g = Group("Opciones", out optionsGroup, true);
            AddWoodBackdrop(g);
            Header(g, "OPCIONES");
            var s = content.settings;
            var sheet = UiKit.Panel(g, "PergaminoOpciones", Color.white);
            sheet.sprite = MenuSprites.Parchment();
            Abs(sheet.rectTransform, 92, 130, 1209, 774);

            var rules = UiKit.Label(sheet.transform,
                "DADO DE ORDEN: caras del 1 al 6, para decidir quién empieza.\nDADO DE MOVIMIENTO: avanza del 1 al 4; las otras caras castigan.\nCADA MINIJUEGO: 30 segundos por jugador o en común, según el modo.",
                27, TextAnchor.UpperLeft, UiKit.Ink);
            Abs(rules.rectTransform, 76, 564, 1050, 98);

            var players = FramePanel(sheet.transform, new Color32(221, 202, 158, 255));
            Abs(players.rectTransform, 72, 434, 500, 94);
            var playersTitle = UiKit.Label(players.transform, "JUGADORES", 25, TextAnchor.MiddleLeft, UiKit.Ink);
            Abs(playersTitle.rectTransform, 18, 45, 260, 34);
            var playersValue = UiKit.Label(players.transform, s.minPlayers + " - " + s.maxPlayers, 34, TextAnchor.MiddleRight, UiKit.Wood);
            Abs(playersValue.rectTransform, 280, 45, 185, 34);
            var playersHint = UiKit.Label(players.transform, "Se elige en la pantalla de selección", 18, TextAnchor.MiddleLeft, UiKit.Wood);
            Abs(playersHint.rectTransform, 18, 12, 450, 28);

            var repeat = FramePanel(sheet.transform, new Color32(221, 202, 158, 255));
            Abs(repeat.rectTransform, 594, 434, 500, 94);
            var repeatTitle = UiKit.Label(repeat.transform, "REPETIR PERSONAJES", 23, TextAnchor.MiddleLeft, UiKit.Ink);
            Abs(repeatTitle.rectTransform, 18, 45, 315, 34);
            var repeatValue = FramePanel(repeat.transform, RepeatColor());
            Abs(repeatValue.rectTransform, 350, 43, 126, 38);
            repeatValueText = UiKit.Label(repeatValue.transform, s.allowRepeatedCharacters ? "SÍ" : "NO", 22, TextAnchor.MiddleCenter, Color.white);
            UiKit.Stretch(repeatValueText.rectTransform);
            repeatButton = repeatValue.gameObject.AddComponent<Button>();
            repeatButton.transition = Selectable.Transition.None;
            repeatButton.targetGraphic = repeatValue;
            repeatButton.onClick.AddListener(ToggleRepeats);
            var repeatHint = UiKit.Label(repeat.transform, "Pulsa para cambiar la regla", 18, TextAnchor.MiddleLeft, UiKit.Wood);
            Abs(repeatHint.rectTransform, 18, 12, 450, 28);

            // Los dos modos usan siempre 30 s por minijuego; solo se ajusta la penalización del dado.
            var duration = FramePanel(sheet.transform, new Color32(221, 202, 158, 255));
            Abs(duration.rectTransform, 72, 306, 1022, 94);
            var durationTitle = UiKit.Label(duration.transform, "DURACIÓN DEL MINIJUEGO", 25, TextAnchor.MiddleLeft, UiKit.Ink);
            Abs(durationTitle.rectTransform, 18, 45, 400, 34);
            var durationValue = UiKit.Label(duration.transform, "30 s", 34, TextAnchor.MiddleRight, UiKit.Wood);
            Abs(durationValue.rectTransform, 700, 42, 300, 38);
            var durationHint = UiKit.Label(duration.transform, "Igual en por turnos y en el juego con celulares.", 18,
                TextAnchor.MiddleLeft, UiKit.Wood);
            Abs(durationHint.rectTransform, 18, 12, 900, 28);
            AddOptionSlider(sheet.rectTransform, "PENALIZACIÓN DE TIEMPO (CARA 6)", s.timePenaltySeconds, 0f, 30f, 5f,
                164f, v => s.timePenaltySeconds = v);
            var note = UiKit.Label(sheet.transform, "Los cambios se aplican a la siguiente partida.", 19, TextAnchor.MiddleCenter, UiKit.Wood);
            Abs(note.rectTransform, 72, 30, 1020, 35);
            BackButton(g);
        }

        Color RepeatColor()
        {
            return content.settings.allowRepeatedCharacters
                ? new Color32(63, 117, 59, 255)
                : new Color32(118, 52, 43, 255);
        }

        void ToggleRepeats()
        {
            var settings = content.settings;
            settings.allowRepeatedCharacters = !settings.allowRepeatedCharacters;
            selection.AllowRepeats = settings.allowRepeatedCharacters;
            var image = repeatButton.GetComponent<Image>();
            if (image != null) image.color = RepeatColor();
            if (repeatValueText != null) repeatValueText.text = settings.allowRepeatedCharacters ? "SÍ" : "NO";
            if (selectionView != null) selectionView.Refresh();
        }

        void AddOptionSlider(RectTransform parent, string label, float value, float min, float max, float step,
            float y, Action<float> setValue)
        {
            var title = UiKit.Label(parent, label, 25, TextAnchor.MiddleLeft, UiKit.Ink);
            Abs(title.rectTransform, 74, y + 52, 890, 36);
            var number = UiKit.Label(parent, "", 25, TextAnchor.MiddleRight, UiKit.Wood);
            Abs(number.rectTransform, 980, y + 52, 135, 36);

            var track = FramePanel(parent, new Color32(84, 49, 30, 255));
            Abs(track.rectTransform, 74, y, 1040, 40);
            var fill = UiKit.Panel(track.transform, "Progreso", new Color32(186, 128, 65, 255));
            var marker = UiKit.Panel(parent, "Moneda", UiKit.Gold);
            marker.sprite = MenuSprites.Circle();
            marker.raycastTarget = false;

            float current = value;
            Action refresh = () =>
            {
                float progress = Mathf.InverseLerp(min, max, current);
                number.text = current.ToString("0") + " s";
                fill.gameObject.SetActive(progress > 0f);
                UiKit.Place(fill.rectTransform, 0, 0, Mathf.Max(0.001f, progress), 1, 5, 5, -2, -5);
                Abs(marker.rectTransform, 74 + 1040 * progress - 16, y - 5, 50, 50);
            };
            Action<float> nudge = delta =>
            {
                current = Mathf.Clamp(Mathf.Round((current + delta) / step) * step, min, max);
                setValue(current);
                refresh();
            };
            refresh();

            var minus = FrameButton(parent, "−", 24, () => nudge(-step), new Color32(143, 87, 47, 255));
            Abs((RectTransform)minus.transform, 24, y, 44, 40);
            var plus = FrameButton(parent, "+", 24, () => nudge(step), new Color32(143, 87, 47, 255));
            Abs((RectTransform)plus.transform, 1120, y, 44, 40);
        }

        void BuildGallery()
        {
            var g = Group("Personajes", out galleryGroup, true);
            AddWoodBackdrop(g);
            Header(g, "PERSONAJES");
            int count = content.characters.Count;
            const int cols = 3;
            const float cw = 380f, ch = 300f, gap = 26f;
            float left = (DesignW - (cols * cw + (cols - 1) * gap)) / 2f;
            for (int i = 0; i < count; i++)
            {
                int col = i % cols, row = i / cols;
                var card = FramePanel(g, new Color32(24, 30, 43, 244));
                Abs(card.rectTransform, left + col * (cw + gap), 800f - ch - row * (ch + gap), cw, ch);
                var c = content.characters[i];
                var glow = UiKit.Panel(card.transform, "Resplandor", new Color(c.mainColor.r, c.mainColor.g, c.mainColor.b, 0.34f));
                glow.sprite = MenuSprites.Circle();
                glow.raycastTarget = false;
                Abs(glow.rectTransform, 20, 36, 138, 225);
                var art = CharacterPortraitLibrary.GetCharacterArtwork(i);
                if (art != null && CharacterPortraitLibrary.GetArtworkMaterial() != null)
                {
                    var portraitObject = new GameObject("ArteDelPersonaje", typeof(RectTransform), typeof(RawImage));
                    portraitObject.transform.SetParent(glow.transform, false);
                    var portrait = portraitObject.GetComponent<RawImage>();
                    UiKit.Stretch(portrait.rectTransform);
                    portrait.texture = art;
                    portrait.material = CharacterPortraitLibrary.GetArtworkMaterial();
                    portrait.uvRect = CharacterPortraitLibrary.GetArtworkUvRect(art, 138f / 225f);
                    portrait.raycastTarget = false;
                }
                else if (c.portrait != null)
                {
                    var portrait = UiKit.Panel(glow.transform, "Retrato", Color.white);
                    portrait.sprite = c.portrait;
                    portrait.preserveAspect = true;
                    portrait.raycastTarget = false;
                    UiKit.Place(portrait.rectTransform, 0, 0, 1, 1, 6, 6, -6, -6);
                }
                var name = UiKit.Label(card.transform, c.displayName, 31, TextAnchor.MiddleLeft, UiKit.Gold);
                Abs(name.rectTransform, 164, 174, 192, 72);
                var desc = UiKit.Label(card.transform, c.description, 21, TextAnchor.UpperLeft, UiKit.Parchment);
                Abs(desc.rectTransform, 164, 42, 192, 124);
            }
            BackButton(g);
        }

        static void AddWoodBackdrop(RectTransform parent)
        {
            var backdrop = UiKit.Panel(parent, "ParedDeMadera", Color.white);
            backdrop.sprite = MenuSprites.WoodWall();
            backdrop.raycastTarget = false;
            UiKit.Stretch(backdrop.rectTransform);
            backdrop.transform.SetAsFirstSibling();
        }

        void Header(RectTransform parent, string text)
        {
            var plaque = FramePanel(parent, new Color32(144, 91, 48, 255));
            Abs(plaque.rectTransform, 445, 886, 500, 128);
            var t = UiKit.Label(parent, text, 66, TextAnchor.MiddleCenter, UiKit.Parchment);
            Abs(t.rectTransform, 455, 897, 480, 105);
        }

        void BackButton(RectTransform parent)
        {
            var back = FrameButton(parent, "VOLVER", 38, () => GoTo(mainGroup, () => StartCoroutine(EnterMain())), new Color32(143, 87, 47, 255));
            Abs((RectTransform)back.transform, 54, 42, 270, 78);
        }
    }
}
