using System;
using UnityEngine;
using UnityEngine.UI;
using RobaColores.Game.Net;
using static RobaColores.Game.Presentation.MenuWidgets;

namespace RobaColores.Game.Presentation
{
    // Sala de espera del modo simultaneo: muestra el codigo QR y la direccion para entrar, y los cuatro asientos
    // (por orden de llegada). COMENZAR se activa con al menos dos telefonos conectados.
    public sealed class LobbyView : MonoBehaviour
    {
        public const int MinPlayers = 2;

        GameContent content;
        Action onStart, onBack;
        RawImage qrImage;
        Text urlText, statusText, hintText;
        Button startButton;
        Image[] seatFrames, seatDots;
        Text[] seatTexts;
        Texture2D qrTexture;
        string shownUrl;

        public static LobbyView Create(RectTransform parent, GameContent content, Action onStart, Action onBack)
        {
            var go = new GameObject("Sala", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            UiKit.Stretch((RectTransform)go.transform);
            var view = go.AddComponent<LobbyView>();
            view.Build((RectTransform)go.transform, content, onStart, onBack);
            return view;
        }

        void Build(RectTransform root, GameContent gameContent, Action start, Action back)
        {
            content = gameContent; onStart = start; onBack = back;

            var title = UiKit.Label(root, "Sala de espera", 96, TextAnchor.MiddleCenter, UiKit.Ink);
            Abs(title.rectTransform, 100, 940, 1193, 130);

            var qrBack = FramePanel(root, Color.white);
            Abs(qrBack.rectTransform, 90, 330, 540, 540);
            var qrRect = UiKit.Rect(qrBack.transform, "QR");
            qrImage = qrRect.gameObject.AddComponent<RawImage>();
            UiKit.Place(qrRect, 0, 0, 1, 1, 18, 18, -18, -18);
            qrImage.color = Color.white;
            qrImage.raycastTarget = false;

            urlText = UiKit.Label(root, "", 38, TextAnchor.MiddleCenter, UiKit.Ink);
            Abs(urlText.rectTransform, 60, 250, 600, 70);
            hintText = UiKit.Label(root, "Escanea el código con la cámara del teléfono.\nTodos deben estar en la misma red Wi-Fi.", 30, TextAnchor.UpperLeft, UiKit.Wood);
            Abs(hintText.rectTransform, 700, 790, 600, 110);

            seatFrames = new Image[Room.MaxSeats]; seatDots = new Image[Room.MaxSeats]; seatTexts = new Text[Room.MaxSeats];
            for (int i = 0; i < Room.MaxSeats; i++)
            {
                var frame = FramePanel(root, UiKit.Parchment);
                Abs(frame.rectTransform, 700, 660 - i * 108, 600, 92);
                seatFrames[i] = frame;
                var dot = UiKit.Panel(frame.transform, "Color", Color.gray);
                Abs(dot.rectTransform, 22, 22, 48, 48);
                seatDots[i] = dot;
                var text = UiKit.Label(frame.transform, "", 34, TextAnchor.MiddleLeft, UiKit.Ink);
                Abs(text.rectTransform, 90, 6, 500, 80);
                seatTexts[i] = text;
            }

            statusText = UiKit.Label(root, "", 32, TextAnchor.MiddleCenter, UiKit.Ink);
            Abs(statusText.rectTransform, 340, 62, 700, 70);
            var backButton = FrameButton(root, "VOLVER", 42, () => { if (onBack != null) onBack(); }, UiKit.ParchmentDark);
            Abs((RectTransform)backButton.transform, 60, 52, 260, 76);
            startButton = FrameButton(root, "COMENZAR", 52, () => { if (onStart != null) onStart(); }, new Color32(0xF2, 0xC2, 0x30, 255));
            Abs((RectTransform)startButton.transform, 1050, 40, 290, 96);
        }

        void OnEnable()
        {
            RoomHost.Open();
            shownUrl = null;
        }

        void Update()
        {
            var host = RoomHost.Instance;
            if (host == null || host.Room == null) return;
            host.Pump(Time.unscaledDeltaTime);   // atiende entradas y salidas; el vestibulo solo mira el estado de los asientos

            if (host.JoinUrl != shownUrl && host.Running) ShowUrl(host.JoinUrl);
            if (!host.Running) { statusText.text = host.Error ?? "No se pudo abrir la sala."; startButton.interactable = false; return; }

            var room = host.Room;
            for (int i = 0; i < Room.MaxSeats; i++)
            {
                var seat = i < room.Seats.Count ? room.Seats[i] : null;
                string who = content.characters.Count > i ? content.characters[i].displayName : "";
                Color color = content.characters.Count > i ? content.characters[i].mainColor : Color.gray;
                seatDots[i].color = seat != null && seat.Connected ? color : new Color(0.55f, 0.5f, 0.42f, 0.5f);
                seatTexts[i].text = seat != null && seat.Connected ? "Jugador " + (i + 1) + "  ·  " + who + "  ·  conectado" : "Jugador " + (i + 1) + "  ·  esperando…";
                seatFrames[i].color = seat != null && seat.Connected ? UiKit.Parchment : UiKit.ParchmentDark;
            }

            int n = room.ConnectedCount;
            startButton.interactable = n >= MinPlayers;
            statusText.text = host.Error != null ? host.Error : n >= MinPlayers ? n + " jugadores listos. Pulsa COMENZAR." : "Faltan jugadores: mínimo " + MinPlayers + " (máximo " + Room.MaxSeats + ").";
        }

        void ShowUrl(string url)
        {
            shownUrl = url;
            urlText.text = url;
            try
            {
                var qr = QrCode.Encode(url);
                const int scale = 10, quiet = 4;
                int side = (qr.Size + quiet * 2) * scale;
                var pixels = new Color32[side * side];
                var white = new Color32(255, 255, 255, 255);
                var black = new Color32(20, 12, 6, 255);
                for (int y = 0; y < side; y++)
                    for (int x = 0; x < side; x++)
                    {
                        int mx = x / scale - quiet, my = y / scale - quiet;
                        // Texture2D empieza abajo: se invierte Y para que el codigo quede derecho.
                        pixels[(side - 1 - y) * side + x] = qr.GetModule(mx, my) ? black : white;
                    }
                if (qrTexture != null) Destroy(qrTexture);
                qrTexture = new Texture2D(side, side, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                qrTexture.SetPixels32(pixels);
                qrTexture.Apply();
                qrImage.texture = qrTexture;
            }
            catch (Exception e) { Debug.LogError("No se pudo crear el QR: " + e.Message); }
        }

        void OnDestroy() { if (qrTexture != null) Destroy(qrTexture); }
    }
}
