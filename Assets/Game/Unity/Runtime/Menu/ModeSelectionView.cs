using System;
using UnityEngine;
using UnityEngine.UI;
using RobaColores.Game.Core;
using static RobaColores.Game.Presentation.MenuWidgets;

namespace RobaColores.Game.Presentation
{
    // Pantalla previa a la partida: el dueno de la sala elige el modo de juego y el mapa.
    // La eleccion se guarda en SessionSetup (Mode y MapIndex) al pulsar CONTINUAR.
    public sealed class ModeSelectionView : MonoBehaviour
    {
        sealed class Card
        {
            public Image frame;
            public Button button;
        }

        static readonly Color Selected = new Color32(0xF2, 0xC2, 0x30, 255);

        GameContent content;
        Action<GameMode> onContinue;
        GameMode mode;
        int mapIndex;
        Card turnsCard, simultaneousCard;
        Card[] mapCards;
        Text summary;

        public static ModeSelectionView Create(RectTransform parent, GameContent content, Action<GameMode> onContinue, Action onBack)
        {
            var go = new GameObject("ModoYMapa", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            UiKit.Stretch((RectTransform)go.transform);
            var view = go.AddComponent<ModeSelectionView>();
            view.Build((RectTransform)go.transform, content, onContinue, onBack);
            return view;
        }

        void Build(RectTransform root, GameContent gameContent, Action<GameMode> continueAction, Action onBack)
        {
            content = gameContent; onContinue = continueAction;
            mode = SessionSetup.Mode == GameMode.Simultaneo ? GameMode.Simultaneo : GameMode.Turnos;
            mapIndex = Mathf.Clamp(SessionSetup.MapIndex, 0, Mathf.Max(0, content.maps.Count - 1));

            var title = UiKit.Label(root, "Modo y mapa", 96, TextAnchor.MiddleCenter, UiKit.Ink);
            Abs(title.rectTransform, 100, 940, 1193, 130);

            // Modo de juego (dos tarjetas grandes).
            var modeLabel = UiKit.Label(root, "Modo de juego", 44, TextAnchor.MiddleLeft, UiKit.Wood);
            Abs(modeLabel.rectTransform, 100, 868, 600, 56);
            turnsCard = BuildCard(root, 100, 640, 560, 215, "Por turnos",
                "Un dispositivo, 6 jugadores. Juegan de uno en uno: cada turno una figura distinta, 60 s. Gana quien llega a la meta con el mejor puntaje.",
                () => SelectMode(GameMode.Turnos));
            simultaneousCard = BuildCard(root, 733, 640, 560, 215, "Simultáneo",
                "2 a 4 jugadores, cada uno en su teléfono (escanean el QR). Todos arman la misma figura: gana el primero que la completa.",
                () => SelectMode(GameMode.Simultaneo));

            // Mapa (una tarjeta por mapa del contenido).
            var mapLabel = UiKit.Label(root, "Mapa", 44, TextAnchor.MiddleLeft, UiKit.Wood);
            Abs(mapLabel.rectTransform, 100, 575, 600, 56);
            int n = Mathf.Max(1, content.maps.Count);
            const float gap = 24f;
            float cw = Mathf.Min(400f, (1193f - gap * (n - 1)) / n);
            float left = (1393f - (n * cw + (n - 1) * gap)) / 2f;
            mapCards = new Card[content.maps.Count];
            for (int i = 0; i < content.maps.Count; i++)
            {
                int index = i;
                var m = content.maps[i];
                string text = (string.IsNullOrEmpty(m.description) ? "" : m.description + "\n") + "Ruta: " + m.routeSteps + " casillas.";
                mapCards[i] = BuildCard(root, left + i * (cw + gap), 250, cw, 305, m.displayName, text, () => SelectMap(index), 42, 28);
            }
            if (content.maps.Count == 0)
            {
                var none = UiKit.Label(root, "No hay mapas en GameContent: se usará el mapa de la escena.", 30, TextAnchor.MiddleCenter, UiKit.Wood);
                Abs(none.rectTransform, 100, 330, 1193, 80);
            }

            summary = UiKit.Label(root, "", 30, TextAnchor.MiddleCenter, UiKit.Ink);
            Abs(summary.rectTransform, 340, 62, 700, 70);

            var back = FrameButton(root, "VOLVER", 42, onBack, UiKit.ParchmentDark);
            Abs((RectTransform)back.transform, 60, 52, 260, 76);
            var go = FrameButton(root, "CONTINUAR", 52, () => Continue(), Selected);
            Abs((RectTransform)go.transform, 1050, 40, 290, 96);

            Refresh();
        }

        Card BuildCard(RectTransform parent, float x, float y, float w, float h, string title, string body, Action onClick, int titleSize = 54, int bodySize = 30)
        {
            var card = new Card();
            card.frame = FramePanel(parent, UiKit.Parchment);
            card.frame.name = "Tarjeta";
            Abs(card.frame.rectTransform, x, y, w, h);
            card.button = card.frame.gameObject.AddComponent<Button>();
            card.button.transition = Selectable.Transition.None;
            card.button.targetGraphic = card.frame;
            card.button.onClick.AddListener(() => onClick());
            var fb = card.frame.gameObject.AddComponent<ButtonFeedback>();
            fb.target = card.frame;
            fb.normal = UiKit.Parchment;
            fb.hover = Color.Lerp(UiKit.Parchment, Color.white, 0.45f);
            fb.pressed = UiKit.Parchment * 0.85f;
            fb.pressed.a = 1f;

            var t = UiKit.Label(card.frame.transform, title, titleSize, TextAnchor.MiddleCenter, UiKit.Ink);
            UiKit.Place(t.rectTransform, 0, 1, 1, 1, 16, -(titleSize + 24), -16, -10);
            var b = UiKit.Label(card.frame.transform, body, bodySize, TextAnchor.UpperCenter, UiKit.Wood);
            UiKit.Place(b.rectTransform, 0, 0, 1, 1, 22, 14, -22, -(titleSize + 28));
            return card;
        }

        void SelectMode(GameMode m) { mode = m; Refresh(); }
        void SelectMap(int i) { mapIndex = i; Refresh(); }

        void Refresh()
        {
            Mark(turnsCard, mode == GameMode.Turnos);
            Mark(simultaneousCard, mode == GameMode.Simultaneo);
            for (int i = 0; i < mapCards.Length; i++) Mark(mapCards[i], i == mapIndex);
            string mapName = content.maps.Count > 0 ? content.maps[mapIndex].displayName : "mapa de la escena";
            summary.text = (mode == GameMode.Turnos ? "Por turnos" : "Simultáneo") + "  ·  " + mapName;
        }

        static void Mark(Card card, bool on)
        {
            var fb = card.frame.GetComponent<ButtonFeedback>();
            var baseColor = on ? Selected : UiKit.Parchment;
            card.frame.color = baseColor;
            fb.normal = baseColor;
            fb.hover = Color.Lerp(baseColor, Color.white, 0.35f);
            fb.pressed = baseColor * 0.85f;
            fb.pressed.a = 1f;
        }

        void Continue()
        {
            SessionSetup.Mode = mode;
            SessionSetup.MapIndex = mapIndex;
            if (onContinue != null) onContinue(mode);
        }
    }
}
