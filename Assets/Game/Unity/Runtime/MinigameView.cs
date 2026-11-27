using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using RobaColores.Game.Core;

namespace RobaColores.Game.Presentation
{
    // Interfaz del minijuego de Pixel Art: referencia, temporizador global y, por cada participante,
    // su cuadricula propia, su paleta con el inventario y su boton de terminar.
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
            public Text titleText;
            public string baseName;
            public int selected;          // indice de paleta, o -1 = borrar
            public RectTransform gridArea;
            public GridLayoutGroup gridLayout;
        }

        GameSession session;
        GameContent content;
        Action<int> onFinishPressed;
        RectTransform root;
        Text timerText;
        readonly List<PlayerPanel> panels = new List<PlayerPanel>();
        RectTransform refArea;
        GridLayoutGroup refLayout;
        bool fitted;
        bool readOnly;                    // modo simultaneo: la pantalla grande solo muestra lo que pintan los telefonos
        Func<int, string> statusOf;       // texto extra junto al nombre (por ejemplo "sin conexion")

        public static MinigameView Create(Transform canvas, GameSession s, GameContent c, IList<string> names, IList<Color> colors, Action<int> onFinish, bool readOnly = false, Func<int, string> statusOf = null)
        {
            var go = new GameObject("MinigameView", typeof(RectTransform));
            go.transform.SetParent(canvas, false);
            var view = go.AddComponent<MinigameView>();
            view.readOnly = readOnly; view.statusOf = statusOf;
            view.Build(s, c, names, colors, onFinish);
            return view;
        }

        void Build(GameSession s, GameContent c, IList<string> names, IList<Color> colors, Action<int> onFinish)
        {
            session = s; content = c; onFinishPressed = onFinish;
            var round = s.Round;
            root = (RectTransform)transform;
            UiKit.Stretch(root);
            var bg = UiKit.Panel(root, "Fondo", UiKit.Dim);
            UiKit.Stretch(bg.rectTransform);

            // Cabecera: referencia, categoria, temporizador global y ayuda.
            var refBox = UiKit.Panel(root, "Referencia", UiKit.ParchmentDark);
            UiKit.Place(refBox.rectTransform, 0, 1, 0, 1, 20, -215, 210, -25);
            var refTitle = UiKit.Label(refBox.transform, "REFERENCIA", 18, TextAnchor.MiddleCenter, UiKit.Ink);
            UiKit.Place(refTitle.rectTransform, 0, 1, 1, 1, 0, -24, 0, 0);
            var refGrid = UiKit.Rect(refBox.transform, "Cuadricula");
            UiKit.Place(refGrid, 0, 0, 1, 1, 10, 8, -10, -28);
            refArea = refGrid;
            var refCells = BuildGrid(refGrid, round.Figure.Width, round.Figure.Height, null, out refLayout);
            for (int y = 0; y < round.Figure.Height; y++)
                for (int x = 0; x < round.Figure.Width; x++)
                    refCells[y * round.Figure.Width + x].color = CellColor(round.Figure.CellAt(x, y));

            var cat = UiKit.Label(root, "Categoría: " + GameText.CategoryName(round.Category), 32, TextAnchor.MiddleLeft, UiKit.Gold);
            UiKit.Place(cat.rectTransform, 0, 1, 0, 1, 230, -70, 830, -22);
            timerText = UiKit.Label(root, "", 70, TextAnchor.MiddleLeft, UiKit.Parchment);
            UiKit.Place(timerText.rectTransform, 0, 1, 0, 1, 230, -170, 530, -80);
            string rule = s.Config.Mode == GameMode.Turnos ? "Es tu turno: tienes " + Mathf.RoundToInt(round.TimeLimit) + " s para esta figura.\nPulsa TERMINAR cuando acabes."
                : s.Config.Mode == GameMode.Simultaneo ? "Gana el primero que complete la figura." : "Cualquier jugador puede pulsar TERMINAR: el desafío acaba para todos.";
            var hint = UiKit.Label(root, "Clic izquierdo: pintar con el color elegido. Clic derecho (o la X): borrar.\n" + rule, 17, TextAnchor.UpperLeft, UiKit.Parchment);
            UiKit.Place(hint.rectTransform, 1, 1, 1, 1, -420, -190, -20, -85);

            // Un panel por participante, repartidos en el ancho.
            var ids = new List<int>(round.ParticipantIds);
            ids.Sort();
            int n = ids.Count;
            // Un solo participante (modo por turnos): panel centrado y no a todo el ancho.
            float span0 = n == 1 ? 0.28f : 0f, span1 = n == 1 ? 0.72f : 1f;
            for (int i = 0; i < n; i++)
                BuildPanel(ids[i], span0 + (span1 - span0) * i / n, span0 + (span1 - span0) * (i + 1) / n, names[ids[i]], colors[ids[i]], n >= 5);
        }

        void BuildPanel(int playerId, float ax0, float ax1, string playerName, Color playerColor, bool compact)
        {
            var round = session.Round;
            var p = new PlayerPanel { playerId = playerId, width = round.Figure.Width, height = round.Figure.Height, selected = 0 };
            var panel = UiKit.Panel(root, "Jugador" + playerId, new Color(UiKit.Wood.r, UiKit.Wood.g, UiKit.Wood.b, 0.95f));
            UiKit.Place(panel.rectTransform, ax0, 0.02f, ax1, 0.7f, 10, 0, -10, 0);

            var header = UiKit.Panel(panel.transform, "Cabecera", playerColor);
            UiKit.Place(header.rectTransform, 0, 1, 1, 1, 0, -40, 0, 0);
            var title = UiKit.Label(header.transform, playerName, compact ? 20 : 26, TextAnchor.MiddleCenter, Color.white);
            p.titleText = title; p.baseName = playerName;
            UiKit.Stretch(title.rectTransform);

            var gridArea = UiKit.Panel(panel.transform, "AreaCuadricula", new Color(0, 0, 0, 0.25f));
            UiKit.Place(gridArea.rectTransform, 0, 0, 1, 1, 8, 128, -8, -48);
            var grid = UiKit.Rect(gridArea.transform, "Cuadricula");
            UiKit.Stretch(grid);
            p.gridArea = grid;
            p.cells = BuildGrid(grid, p.width, p.height, readOnly ? (Action<int, int, bool>)null : (cx, cy, paint) => OnCell(p, cx, cy, paint), out p.gridLayout);

            p.notice = UiKit.Label(gridArea.transform, "", 22, TextAnchor.MiddleCenter, UiKit.Gold);
            UiKit.Stretch(p.notice.rectTransform);

            // Paleta (con unidades disponibles del inventario) + goma.
            int colorCount = content.palette.Count;
            var paletteRow = UiKit.Rect(panel.transform, "Paleta");
            UiKit.Place(paletteRow, 0, 0, 1, 0, 8, 66, -8, 120);
            p.counts = new Text[colorCount];
            p.frames = new GameObject[colorCount + 1];
            for (int c = 0; c <= colorCount; c++)
            {
                int index = c < colorCount ? c : -1;
                float f0 = (float)c / (colorCount + 1), f1 = (float)(c + 1) / (colorCount + 1);
                var frame = UiKit.Panel(paletteRow, "Marco", UiKit.Gold);
                UiKit.Place(frame.rectTransform, f0, 0, f1, 1, 0, 0, 0, 0);
                frame.gameObject.SetActive(index == p.selected);
                p.frames[c] = frame.gameObject;
                var color = index >= 0 ? content.palette.entries[index].color : UiKit.ParchmentDark;
                var btn = UiKit.MakeButton(paletteRow, index >= 0 ? "" : "X", color, 22, () => Select(p, index));
                if (readOnly) btn.interactable = false;
                UiKit.Place((RectTransform)btn.transform, f0, 0, f1, 1, 3, 3, -3, -3);
                if (index >= 0)
                {
                    var count = UiKit.Label(btn.transform, "", compact ? 10 : 13, TextAnchor.LowerCenter, ContrastText(color));
                    UiKit.Stretch(count.rectTransform);
                    p.counts[index] = count;
                }
                else btn.GetComponentInChildren<Text>().color = UiKit.Ink;
            }

            p.finish = UiKit.MakeButton(panel.transform, "TERMINAR", UiKit.Wood, compact ? 20 : 26, () => onFinishPressed(playerId));
            UiKit.Place((RectTransform)p.finish.transform, 0, 0, 1, 0, 8, 12, -8, 56);
            p.finish.GetComponent<Image>().color = new Color32(0x9C, 0x2B, 0x2B, 255);
            if (readOnly) p.finish.gameObject.SetActive(false);

            panels.Add(p);
            RefreshCounts(p);
        }

        Image[] BuildGrid(RectTransform parent, int w, int h, Action<int, int, bool> onCell, out GridLayoutGroup layout)
        {
            layout = parent.gameObject.AddComponent<GridLayoutGroup>();
            layout.cellSize = new Vector2(20, 20);
            layout.spacing = new Vector2(1f, 1f);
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
            float cell = Mathf.Floor(Mathf.Min((r.width - w) / w, (r.height - h) / h));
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
        }

        // Llamado cada frame por el controlador mientras el minijuego esta en curso.
        public void Tick()
        {
            var round = session.Round;
            if (round == null) return;
            if (!fitted && refArea.rect.width > 8f)
            {
                Fit(refLayout, refArea, round.Figure.Width, round.Figure.Height);
                foreach (var p in panels) Fit(p.gridLayout, p.gridArea, p.width, p.height);
                fitted = true;
            }

            int secs = Mathf.CeilToInt(round.TimeRemaining);
            timerText.text = (secs / 60).ToString("00") + ":" + (secs % 60).ToString("00");
            timerText.color = secs <= 10 ? new Color32(0xFF, 0x6A, 0x5A, 255) : UiKit.Parchment;
            foreach (var p in panels)
            {
                float lockLeft = round.LockRemaining(p.playerId);
                if (readOnly)
                {
                    var grid = round.GridOf(p.playerId);
                    for (int y = 0; y < p.height; y++)
                        for (int x = 0; x < p.width; x++)
                        {
                            var want = CellColor(grid.Get(x, y));
                            var img = p.cells[y * p.width + x];
                            if (img.color != want) img.color = want;
                        }
                    RefreshCounts(p);
                    p.titleText.text = p.baseName + (statusOf != null ? statusOf(p.playerId) : "");
                }
                if (lockLeft > 0f) { p.notice.text = "PENALIZACIÓN\n" + Mathf.CeilToInt(lockLeft) + " s"; p.noticeUntil = 0f; }
                else if (p.noticeUntil == 0f && p.notice.text.StartsWith("PENALIZACI")) p.notice.text = "";
                else if (p.noticeUntil > 0f && Time.unscaledTime > p.noticeUntil) { p.notice.text = ""; p.noticeUntil = 0f; }
                p.finish.interactable = !round.Finished;
            }
        }

        public void Close() { Destroy(gameObject); }
    }
}
