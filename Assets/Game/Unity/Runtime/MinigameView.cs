using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using RobaColores.Game.Core;
using RobaColores.Game.Network;

namespace RobaColores.Game.Presentation
{
    // Interfaz del minijuego de Pixel Art: referencia, temporizador de 30 s por jugador (por turnos)
    // o comun (simultaneo), y por cada participante su cuadricula, paleta e inventario.
    // El layout usa anclas relativas, asi que se adapta a cualquier relacion de aspecto.
    public sealed class MinigameView : MonoBehaviour
    {
        sealed class PlayerPanel
        {
            public int playerId;
            public int width, height;
            public Image[] cells;
            public Text[] counts;
            public GameObject[] frames;
            public Text notice;
            public float noticeUntil;
            public Button finish;
            public int selected;          // indice de paleta, o -1 = borrar
            public bool disconnected;     // el móvil dejó de responder
            public RectTransform gridArea;
            public GridLayoutGroup gridLayout;
        }

        GameSession session;
        GameContent content;
        IList<string> playerNames;
        IList<Color> playerColors;
        Action<int> onFinishPressed;
        Action onInventoryChanged;
        RectTransform root;
        Text timerText;
        readonly List<PlayerPanel> panels = new List<PlayerPanel>();
        RectTransform refArea;
        GridLayoutGroup refLayout;
        Image[] refCells;
        Text refTitle;
        int refWidth, refHeight, refShownPlayer = -1;
        bool fitted;
        float mirrorNext;
        int activeTurnPlayer = -1;   // modo por turnos: unico jugador cuyo panel se muestra
        bool turnBased;
        Text turnLabel;

        public static MinigameView Create(Transform canvas, GameSession s, GameContent c, IList<string> names, IList<Color> colors,
            Action<int> onFinish, Action onInventoryChanged = null)
        {
            var go = new GameObject("MinigameView", typeof(RectTransform));
            go.transform.SetParent(canvas, false);
            var view = go.AddComponent<MinigameView>();
            view.Build(s, c, names, colors, onFinish, onInventoryChanged);
            return view;
        }

        void Build(GameSession s, GameContent c, IList<string> names, IList<Color> colors, Action<int> onFinish, Action onInventoryChanged)
        {
            session = s; content = c; onFinishPressed = onFinish; this.onInventoryChanged = onInventoryChanged;
            playerNames = names; playerColors = colors;
            var round = s.Round;
            root = (RectTransform)transform;
            UiKit.Stretch(root);
            var bg = UiKit.Panel(root, "Fondo", new Color(0.025f, 0.06f, 0.11f, 0.46f));
            UiKit.Stretch(bg.rectTransform);

            var header = MenuWidgets.FramePanel(root, new Color32(65, 42, 31, 246));
            UiKit.Place(header.rectTransform, 0, 1, 1, 1, 0, -105, 0, 0);

            var refBox = MenuWidgets.FramePanel(root, UiKit.Parchment);
            UiKit.Place(refBox.rectTransform, 0, 1, 0, 1, 18, -324, 326, -16);
            refTitle = UiKit.Label(refBox.transform, "REFERENCIA", 18, TextAnchor.MiddleCenter, UiKit.Ink);
            UiKit.Place(refTitle.rectTransform, 0, 1, 1, 1, 4, -30, -4, -4);
            var refGrid = UiKit.Rect(refBox.transform, "Cuadricula");
            UiKit.Place(refGrid, 0, 0, 1, 1, 12, 12, -12, -38);
            refArea = refGrid;

            turnBased = session.Mode == GameMode.TurnBased;
            if (!turnBased)
            {
                refWidth = round.Figure.Width; refHeight = round.Figure.Height;
                refCells = BuildGrid(refGrid, refWidth, refHeight, null, out refLayout);
                ShowReference(round.Figure, -1);
            }
            else
            {
                // Cada jugador tiene su propia figura: la referencia grande va cambiando de uno en uno.
                var idsForSize = new List<int>(round.ParticipantIds);
                foreach (var id in idsForSize)
                {
                    var own = round.FigureOf(id);
                    refWidth = Mathf.Max(refWidth, own.Width);
                    refHeight = Mathf.Max(refHeight, own.Height);
                }
                refCells = BuildGrid(refGrid, refWidth, refHeight, null, out refLayout);
            }

            var eyebrow = UiKit.Label(root, "DESAFÍO DE PIXEL ART", 18, TextAnchor.MiddleLeft, new Color32(232, 192, 111, 255));
            UiKit.Place(eyebrow.rectTransform, 0, 1, 0, 1, 354, -34, 520, -8);
            var cat = UiKit.Label(root, "Categoría: " + GameText.CategoryName(round.Category), 34, TextAnchor.MiddleLeft, UiKit.Parchment);
            UiKit.Place(cat.rectTransform, 0, 1, 0.63f, 1, 354, -88, 0, -36);
            timerText = UiKit.Label(root, "", 52, TextAnchor.MiddleCenter, UiKit.Parchment);
            UiKit.Place(timerText.rectTransform, 0.65f, 1, 0.81f, 1, 0, -92, 0, -16);
            bool simultaneousMode = session.Mode == GameMode.Simultaneous;
            var simultaneous = UiKit.Label(root, simultaneousMode ? "TODOS JUEGAN A LA VEZ" : "UN JUGADOR POR TURNO", 20, TextAnchor.MiddleCenter, UiKit.Gold);
            UiKit.Place(simultaneous.rectTransform, 0.82f, 1, 1, 1, 0, -92, -18, -24);
            if (turnBased) turnLabel = simultaneous;
            var hint = UiKit.Label(root, simultaneousMode
                    ? "Pinta en tu móvil · tus trazos aparecen aquí en vivo\nEl primero que termine gana."
                    : "Clic izquierdo: pintar · clic derecho o X: borrar\nTermina cuando hayas completado tu figura.",
                16, TextAnchor.MiddleLeft, UiKit.Parchment);
            UiKit.Place(hint.rectTransform, 0.52f, 1, 0.86f, 1, 0, -156, 0, -108);

            // Hasta cuatro jugadores ocupan una fila; con cinco o seis se usa una rejilla 3 x 2
            // a la derecha de la referencia para que las cuadriculas sigan siendo legibles.
            var ids = new List<int>(round.ParticipantIds);
            ids.Sort();
            int n = ids.Count;
            if (n > 4)
            {
                const int columns = 3;
                int rows = (n + columns - 1) / columns;
                const float left = 0.185f, right = 0.992f, bottom = 0.015f, top = 0.85f;
                const float gapX = 0.006f, gapY = 0.012f;
                float cellWidth = (right - left - (columns - 1) * gapX) / columns;
                float cellHeight = (top - bottom - (rows - 1) * gapY) / rows;
                for (int i = 0; i < n; i++)
                {
                    int row = i / columns, col = i % columns;
                    int inRow = Mathf.Min(columns, n - row * columns);
                    float rowWidth = inRow * cellWidth + (inRow - 1) * gapX;
                    float rowLeft = left + (right - left - rowWidth) * 0.5f;
                    float x0 = rowLeft + col * (cellWidth + gapX);
                    float y1 = top - row * (cellHeight + gapY);
                    BuildPanel(ids[i], x0, x0 + cellWidth, y1 - cellHeight, y1, names[ids[i]], colors[ids[i]], true);
                }
            }
            else
            {
                for (int i = 0; i < n; i++)
                    BuildPanel(ids[i], (float)i / n, (float)(i + 1) / n, 0.015f, 0.54f,
                        names[ids[i]], colors[ids[i]], n >= 4);
            }
            if (turnBased && ids.Count > 0)
            {
                UpdateTurnVisibility();
                ShowReference(round.FigureOf(activeTurnPlayer), activeTurnPlayer);
            }
        }

        // Por turnos solo se ve la cuadricula del jugador que debe pintar. Al terminar su figura
        // se muestra la del siguiente; asi se juega "de uno por uno" tambien en la pantalla.
        void UpdateTurnVisibility()
        {
            var round = session.Round;
            if (round == null) return;
            int next = round.ActiveTurnPlayerId;
            if (next < 0) next = -1;
            activeTurnPlayer = next;
            foreach (var p in panels)
                if (p != null) p.gridArea.gameObject.transform.parent.gameObject.SetActive(p.playerId == next);
            if (turnLabel != null)
            {
                var ids = new List<int>(round.ParticipantIds); ids.Sort();
                int total = ids.Count, index = next < 0 ? total : ids.IndexOf(next) + 1;
                string who = next >= 0 && playerNames != null && next < playerNames.Count ? playerNames[next] : "";
                turnLabel.text = next < 0 ? "TODOS TERMINARON" : "TURNO " + index + "/" + total + " · " + who;
                turnLabel.color = next >= 0 && playerColors != null && next < playerColors.Count ? playerColors[next] : UiKit.Gold;
            }
        }

        void BuildPanel(int playerId, float ax0, float ax1, float bottom, float top,
            string playerName, Color playerColor, bool compact)
        {
            var round = session.Round;
            var own = round.FigureOf(playerId);
            var p = new PlayerPanel { playerId = playerId, width = own.Width, height = own.Height, selected = 0 };
            var panel = MenuWidgets.FramePanel(root, new Color32(58, 39, 31, 250));
            panel.name = "Jugador" + playerId;
            UiKit.Place(panel.rectTransform, ax0, bottom, ax1, top, 8, 0, -8, 0);

            var header = MenuWidgets.FramePanel(panel.transform, playerColor);
            UiKit.Place(header.rectTransform, 0, 1, 1, 1, 10, -49, -10, -8);
            var title = UiKit.Label(header.transform, playerName, compact ? 19 : 26, TextAnchor.MiddleCenter, Color.white);
            UiKit.Stretch(title.rectTransform);

            var gridArea = MenuWidgets.FramePanel(panel.transform, UiKit.ParchmentDark);
            UiKit.Place(gridArea.rectTransform, 0, 0, 1, 1, 14, 116, -14, -58);
            var grid = UiKit.Rect(gridArea.transform, "Cuadricula");
            UiKit.Place(grid, 0, 0, 1, 1, 10, 10, -10, -10);
            p.gridArea = grid;
            p.cells = BuildGrid(grid, p.width, p.height, (cx, cy, paint) => OnCell(p, cx, cy, paint), out p.gridLayout);

            p.notice = UiKit.Label(gridArea.transform, "", 22, TextAnchor.MiddleCenter, UiKit.Gold);
            UiKit.Stretch(p.notice.rectTransform);

            // Paleta (con unidades disponibles del inventario) + goma.
            int colorCount = content.palette.Count;
            var paletteRow = UiKit.Rect(panel.transform, "Paleta");
            UiKit.Place(paletteRow, 0, 0, 1, 0, 12, 62, -12, 112);
            p.counts = new Text[colorCount];
            p.frames = new GameObject[colorCount + 1];
            for (int c = 0; c <= colorCount; c++)
            {
                int index = c < colorCount ? c : -1;
                float f0 = (float)c / (colorCount + 1), f1 = (float)(c + 1) / (colorCount + 1);
                var frame = MenuWidgets.FramePanel(paletteRow, UiKit.Gold);
                UiKit.Place(frame.rectTransform, f0, 0, f1, 1, 0, 0, 0, 0);
                frame.gameObject.SetActive(index == p.selected);
                p.frames[c] = frame.gameObject;
                var color = index >= 0 ? content.palette.entries[index].color : UiKit.ParchmentDark;
                var btn = MenuWidgets.FrameButton(paletteRow, index >= 0 ? "" : "X", compact ? 18 : 22, () => Select(p, index), color);
                UiKit.Place((RectTransform)btn.transform, f0, 0, f1, 1, 3, 3, -3, -3);
                if (index >= 0)
                {
                    var count = UiKit.Label(btn.transform, "", compact ? 10 : 13, TextAnchor.LowerCenter, ContrastText(color));
                    UiKit.Stretch(count.rectTransform);
                    p.counts[index] = count;
                }
                else btn.GetComponentInChildren<Text>().color = UiKit.Ink;
            }

            // En QR termina el móvil. El PC es solo un espejo: sin botón TERMINAR ni pintado local.
            if (session.Mode == GameMode.TurnBased)
            {
                p.finish = MenuWidgets.FrameButton(panel.transform, "TERMINAR", compact ? 18 : 24, () => onFinishPressed(playerId), new Color32(0x9C, 0x2B, 0x2B, 255));
                UiKit.Place((RectTransform)p.finish.transform, 0, 0, 1, 0, 14, 10, -14, 52);
            }

            panels.Add(p);
            RefreshCounts(p);
        }

        // Muestra la figura de un jugador en la referencia grande (modo por turnos) o la comun (simultaneo).
        void ShowReference(FigureDefinition figure, int playerId)
        {
            if (figure == null || refCells == null) return;
            refShownPlayer = playerId;
            refLayout.constraintCount = figure.Width;
            for (int y = 0; y < refHeight; y++)
                for (int x = 0; x < refWidth; x++)
                {
                    var cell = refCells[y * refWidth + x];
                    bool used = x < figure.Width && y < figure.Height;
                    cell.gameObject.SetActive(used);
                    if (used) cell.color = CellColor(figure.CellAt(x, y));
                }
            if (refTitle != null)
                refTitle.text = playerId < 0 ? "REFERENCIA" : "REFERENCIA · JUGADOR " + (playerId + 1);
            if (fitted && refArea.rect.width > 8f) Fit(refLayout, refArea, figure.Width, figure.Height);
        }

        Image[] BuildGrid(RectTransform parent, int w, int h, Action<int, int, bool> onCell, out GridLayoutGroup layout)
        {
            layout = parent.gameObject.AddComponent<GridLayoutGroup>();
            layout.cellSize = new Vector2(20, 20);
            layout.spacing = new Vector2(2f, 2f);
            layout.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            layout.constraintCount = w;
            layout.childAlignment = TextAnchor.MiddleCenter;
            var cells = new Image[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    var img = UiKit.Panel(parent, "c" + x + "_" + y, CellColor(PixelGrid.Empty));
                    cells[y * w + x] = img;
                    if (onCell != null)
                    {
                        int cx = x, cy = y;
                        img.gameObject.AddComponent<CellHandler>().onAction = paint => onCell(cx, cy, paint);
                    }
                    else img.raycastTarget = false;
                }
            return cells;
        }

        // El tamano de celda depende del rectangulo real disponible: se ajusta en cuanto el layout existe.
        void Fit(GridLayoutGroup layout, RectTransform area, int w, int h)
        {
            var r = area.rect;
            float cell = Mathf.Floor(Mathf.Min(
                (r.width - (w - 1) * layout.spacing.x) / w,
                (r.height - (h - 1) * layout.spacing.y) / h));
            if (cell < 4f) cell = 4f;
            layout.cellSize = new Vector2(cell, cell);
        }

        Color CellColor(int paletteIndex)
        {
            return paletteIndex >= 0 ? content.palette.entries[paletteIndex].color : new Color32(0xE6, 0xD9, 0xAE, 255);
        }

        static Color ContrastText(Color c)
        {
            return (c.r * 0.3f + c.g * 0.6f + c.b * 0.1f) > 0.55f ? UiKit.Ink : Color.white;
        }

        void Select(PlayerPanel p, int index)
        {
            p.selected = index;
            int colorCount = content.palette.Count;
            for (int c = 0; c <= colorCount; c++) p.frames[c].SetActive((c < colorCount ? c : -1) == index);
        }

        void OnCell(PlayerPanel p, int x, int y, bool paint)
        {
            if (session.Mode != GameMode.TurnBased) return;
            if (session.Phase != GamePhase.MinigameRunning) return;
            var round = session.Round;
            PaintResult res = (paint && p.selected >= 0) ? round.TryPaint(p.playerId, x, y, p.selected) : round.TryErase(p.playerId, x, y);
            if (res == PaintResult.Ok)
            {
                p.cells[y * p.width + x].color = CellColor(round.GridOf(p.playerId).Get(x, y));
                RefreshCounts(p);
            }
            else if (res == PaintResult.NoUnits) Notice(p, "Sin unidades\nde ese color");
        }

        void Notice(PlayerPanel p, string text)
        {
            p.notice.text = text;
            p.noticeUntil = Time.unscaledTime + 1.5f;
        }

        void RefreshCounts(PlayerPanel p)
        {
            var inv = session.GetPlayer(p.playerId).Inventory;
            for (int c = 0; c < p.counts.Length; c++) p.counts[c].text = inv.Get(c).ToString();
            if (onInventoryChanged != null) onInventoryChanged();   // la tripulacion ve el total al subir/bajar
        }

        // En modo simultáneo el servidor guarda las mismas cuadrículas que ven los móviles.
        // Copiarlas aquí convierte cada panel en un espejo en vivo de lo que pinta cada jugador.
        void SyncFromPhones()
        {
            var server = PhoneSessionServer.Instance;
            var snapshots = server != null ? server.SnapshotMinigame() : null;
            if (snapshots == null) return;
            foreach (var snap in snapshots)
            {
                var p = panels.Find(x => x.playerId == snap.PlayerId);
                if (p == null || p.cells == null || snap.Cells == null) continue;
                for (int i = 0; i < p.cells.Length && i < snap.Cells.Length; i++)
                    p.cells[i].color = CellColor(snap.Cells[i]);
                p.disconnected = !snap.Online;
                RefreshCounts(p);
            }
        }

        // Llamado cada frame por el controlador mientras el minijuego esta en curso.
        public void Tick()
        {
            var round = session.Round;
            if (round == null) return;
            if (session.Mode == GameMode.Simultaneous && Time.unscaledTime >= mirrorNext)
            {
                mirrorNext = Time.unscaledTime + 0.12f;
                SyncFromPhones();
            }
            if (session.Mode == GameMode.TurnBased)
            {
                // "Uno por uno": solo se ve y se puede pintar la cuadricula de quien va ahora.
                int previous = activeTurnPlayer;
                UpdateTurnVisibility();
                if (activeTurnPlayer != previous)
                {
                    if (fitted)
                    {
                        var active = panels.Find(x => x.playerId == activeTurnPlayer);
                        if (active != null) Fit(active.gridLayout, active.gridArea, active.width, active.height);
                    }
                    if (activeTurnPlayer >= 0) ShowReference(round.FigureOf(activeTurnPlayer), activeTurnPlayer);
                }
            }
            if (!fitted && refArea.rect.width > 8f)
            {
                var shown = session.Mode == GameMode.TurnBased && refShownPlayer >= 0
                    ? round.FigureOf(refShownPlayer) : round.Figure;
                Fit(refLayout, refArea, shown.Width, shown.Height);
                foreach (var p in panels)
                    if (!turnBased || p.playerId == activeTurnPlayer) Fit(p.gridLayout, p.gridArea, p.width, p.height);
                fitted = true;
            }

            int secs = Mathf.CeilToInt(turnBased && activeTurnPlayer >= 0
                ? round.TimeRemainingFor(activeTurnPlayer) : round.TimeRemaining);
            timerText.text = (secs / 60).ToString("00") + ":" + (secs % 60).ToString("00");
            timerText.color = secs <= 10 ? new Color32(0xFF, 0x6A, 0x5A, 255) : UiKit.Parchment;
            foreach (var p in panels)
            {
                bool done = round.IsPlayerDone(p.playerId);
                bool localInput = session.Mode == GameMode.TurnBased && !round.Finished && !done &&
                                  p.playerId == activeTurnPlayer;
                if (p.finish != null) p.finish.interactable = localInput;
                foreach (var cell in p.cells) cell.raycastTarget = localInput;
                if (done) { p.notice.text = "¡FIGURA TERMINADA!"; p.noticeUntil = 0f; continue; }
                if (p.disconnected) { p.notice.text = "DESCONECTADO\nESPERANDO..."; p.noticeUntil = 0f; continue; }
                float lockLeft = round.LockRemaining(p.playerId);
                if (lockLeft > 0f) { p.notice.text = "PENALIZACIÓN\n" + Mathf.CeilToInt(lockLeft) + " s"; p.noticeUntil = 0f; }
                else if (p.noticeUntil == 0f && p.notice.text.StartsWith("PENALIZACI")) p.notice.text = "";
                else if (p.noticeUntil > 0f && Time.unscaledTime > p.noticeUntil) { p.notice.text = ""; p.noticeUntil = 0f; }
            }
        }

        public void Close() { Destroy(gameObject); }
    }
}
