using System;
using RobaColores.Map;
using UnityEngine;
using UnityEngine.UI;

namespace RobaColores.Game.Presentation
{
    // Vista previa real del mapa elegido: instancia el prefab y renderiza su camara isometrica
    // en una RenderTexture. Solo hay un mapa instanciado a la vez, asi que el coste es bajo.
    public sealed class MapPreview : IDisposable
    {
        const int TextureW = 512;
        const int TextureH = 384;

        readonly RawImage target;
        RenderTexture renderTexture;
        GameObject instance;
        Camera previewCamera;
        Texture2D fallback;
        string currentId;

        public MapPreview(RawImage target)
        {
            this.target = target;
            if (target != null) target.raycastTarget = false;
        }

        public string CurrentId { get { return currentId; } }

        public void Show(string id)
        {
            if (string.IsNullOrEmpty(id) || id == currentId && instance != null) return;
            Clear();
            currentId = id;

            var def = MapCatalog.Get(id);
            var prefab = Resources.Load<GameObject>(def != null ? def.ResourcesKey : "Maps/" + id);
            if (prefab != null)
            {
                instance = UnityEngine.Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
                instance.name = "VistaPrevia_" + id;
                previewCamera = instance.GetComponentInChildren<Camera>(true);
            }

            if (previewCamera == null)
            {
                ShowFallback(id, def);
                return;
            }

            renderTexture = new RenderTexture(TextureW, TextureH, 24)
            {
                name = "MapaPreview_" + id,
                filterMode = FilterMode.Bilinear,
                antiAliasing = 1
            };
            renderTexture.Create();
            previewCamera.targetTexture = renderTexture;
            previewCamera.orthographic = true;
            previewCamera.orthographicSize = def != null && def.CameraSize > 0f ? def.CameraSize : 20f;
            previewCamera.clearFlags = CameraClearFlags.SolidColor;
            previewCamera.backgroundColor = new Color(0.055f, 0.09f, 0.15f, 1f);
            previewCamera.cullingMask = 1 << 0;   // solo escena, nunca la UI del menu
            previewCamera.enabled = true;
            previewCamera.Render();
            if (target != null) target.texture = renderTexture;
        }

        // Si no hay prefab, se dibuja un mapa del tesoro en pixel art con los colores del mapa.
        void ShowFallback(string id, MapDefinition def)
        {
            fallback = new Texture2D(256, 192, TextureFormat.RGBA32, false);
            fallback.name = "MapaFallback_" + id;
            fallback.filterMode = FilterMode.Point;
            var accent = Color.white;
            ColorUtility.TryParseHtmlString(def != null ? def.Accent : "#F2C230", out accent);
            var sea = new Color(0.07f, 0.16f, 0.27f);
            var sand = new Color(0.85f, 0.74f, 0.47f);
            var ink = new Color(0.18f, 0.11f, 0.07f);
            var pixels = new Color[256 * 192];
            for (int y = 0; y < 192; y++)
            {
                for (int x = 0; x < 256; x++)
                {
                    float u = (x - 128f) / 112f, v = (y - 96f) / 78f;
                    float d = u * u + v * v + 0.12f * Mathf.Sin(x * 0.09f) * Mathf.Cos(y * 0.11f);
                    Color c = d < 1f ? (d < 0.62f ? sand : Color.Lerp(sand, accent, 0.5f)) : sea;
                    float path = Mathf.Abs(x - (128f + Mathf.Sin(y * 0.045f) * 42f));
                    if (d < 1f && path < 3f) c = accent;
                    if (x > 196 && x < 214 && y > 126 && y < 144) c = ink;
                    pixels[y * 256 + x] = c;
                }
            }
            fallback.SetPixels(pixels);
            fallback.Apply();
            if (target != null) target.texture = fallback;
        }

        public void Clear()
        {
            if (previewCamera != null && renderTexture != null) previewCamera.targetTexture = null;
            if (instance != null) UnityEngine.Object.Destroy(instance);
            if (renderTexture != null)
            {
                renderTexture.Release();
                UnityEngine.Object.Destroy(renderTexture);
            }
            if (fallback != null) UnityEngine.Object.Destroy(fallback);
            instance = null;
            previewCamera = null;
            renderTexture = null;
            fallback = null;
            if (target != null) target.texture = null;
        }

        public void Dispose()
        {
            Clear();
            currentId = null;
        }
    }
}
