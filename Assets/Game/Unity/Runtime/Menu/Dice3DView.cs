using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace RobaColores.Game.Presentation
{
    // Dado 3D generado por codigo para la partida: se pega a la camara (por eso siempre esta delante del mapa
    // y por debajo del canvas ScreenSpaceOverlay) y dibuja sus seis caras con texturas pixel art.
    // No depende de arte ni de la luz global de la escena: lleva su propia luz puntual de pequeño alcance.
    public sealed class Dice3DView : MonoBehaviour
    {
        public enum Kind { Order, Movement }

        const int N = 128;                       // resolucion de cada cara
        const int ParticleCount = 10;
        const float SpinDuration = 1.12f;        // giros + salto
        const float BounceDuration = 0.28f;      // rebote final (1.12 + 0.28 = ~1.4 s)
        const float ParticleDuration = 0.55f;

        // Paleta del juego (hex: D8363A, F08A24, F2D335, 3FAE4A, 3C78D8, 8E4FBF, 2B2B33, F4EFE0).
        static readonly Color32 Red = new Color32(0xD8, 0x36, 0x3A, 255);
        static readonly Color32 Orange = new Color32(0xF0, 0x8A, 0x24, 255);
        static readonly Color32 Gold = new Color32(0xF2, 0xD3, 0x35, 255);
        static readonly Color32 Green = new Color32(0x3F, 0xAE, 0x4A, 255);
        static readonly Color32 Blue = new Color32(0x3C, 0x78, 0xD8, 255);
        static readonly Color32 Purple = new Color32(0x8E, 0x4F, 0xBF, 255);
        static readonly Color32 Ink = new Color32(0x2B, 0x2B, 0x33, 255);
        static readonly Color32 Cloth = new Color32(0xF4, 0xEF, 0xE0, 255);
        static readonly Color32 Wood = new Color32(0x6B, 0x44, 0x23, 255);
        static readonly Color32 WoodDark = new Color32(0x3B, 0x26, 0x18, 255);

        static readonly Color32[] PipAccents = { Red, Orange, Gold, Green, Blue, Purple };

        // Orden de caras elegido por esta clase (indice de logica -> normal local del cubo).
        // 0=+Z, 1=+X, 2=-Z, 3=-X, 4=+Y, 5=-Y.
        // El segundo array es la direccion que debe quedar "arriba" en la textura de cada cara.
        static readonly Vector3[] FaceNormals =
        {
            Vector3.forward, Vector3.right, Vector3.back, Vector3.left, Vector3.up, Vector3.down
        };
        static readonly Vector3[] FaceUps =
        {
            Vector3.up, Vector3.up, Vector3.up, Vector3.up, Vector3.back, Vector3.forward
        };

        // Digitos 5x7 para las caras de movimiento (1..4).
        static readonly string[] DigitRows1 = { ".##..", "###..", "..#..", "..#..", "..#..", "..#..", "#####" };
        static readonly string[] DigitRows2 = { "#####", "....#", "....#", "#####", "#....", "#....", "#####" };
        static readonly string[] DigitRows3 = { "#####", "....#", "....#", ".####", "....#", "....#", "#####" };
        static readonly string[] DigitRows4 = { "#...#", "#...#", "#...#", "#####", "....#", "....#", "....#" };

        Camera cam;
        Kind kind;
        float distance;           // distancia hacia delante en el espacio local de la camara
        float baseScale;          // tamano de una arista del cubo en unidades del mundo
        float pulse = 1f;         // escala pulsante durante el lanzamiento
        float jumpOffset;         // desplazamiento vertical del salto
        bool rolling;
        bool disposed;
        bool visible = true;
        bool particlesActive;
        float particleAge;

        Transform cube;
        Mesh cubeMesh;
        MeshRenderer cubeRenderer;
        Light dieLight;
        Material[] faceMaterials;
        Texture2D[] faceTextures;
        Material particleMaterial;
        Texture2D particleTexture;
        Transform[] particles;
        Vector3[] particleDirections;
        float[] particleSizes;
        float[] particleSpin;

        public bool IsRolling { get { return rolling; } }
        public int CurrentFace { get; private set; }
        public Kind DieKind { get { return kind; } }

        // Crea el dado como hijo de la camara. Con camara ortografica usa orthographicSize; con perspectiva
        // usa fov y la distancia para que el cubo ocupe ~27% de la altura de pantalla.
        public static Dice3DView Create(Camera camera, Kind kind, int layer = 0)
        {
            Camera target = camera != null ? camera : Camera.main;
            if (target == null)
            {
                Debug.LogError("Dice3DView.Create necesita una camara (o Camera.main).");
                return null;
            }

            var root = new GameObject(kind == Kind.Order ? "DadoOrden3D" : "DadoMovimiento3D");
            root.transform.SetParent(target.transform, false);
            root.transform.localRotation = Quaternion.identity;
            root.transform.localScale = Vector3.one;

            var view = root.AddComponent<Dice3DView>();
            view.Build(target, kind, layer);
            if (layer != 0) SetLayerRecursively(root.transform, layer);
            return view;
        }

        static void SetLayerRecursively(Transform node, int layer)
        {
            node.gameObject.layer = layer;
            for (int i = 0; i < node.childCount; i++) SetLayerRecursively(node.GetChild(i), layer);
        }

        void Build(Camera cameraRef, Kind dieKind, int layer)
        {
            cam = cameraRef;
            kind = dieKind;
            float near = Mathf.Max(0.01f, cam.nearClipPlane);
            distance = Mathf.Clamp(near * 2f, 0.9f, 2.5f);

            BuildCube();
            BuildLight(layer);
            BuildParticles();
            ShowFace(0);
            LateUpdate(); // coloca y escala el dado antes del primer render
        }

        void BuildCube()
        {
            var go = new GameObject("Cubo");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;

            // El cubo de Unity tiene una sola submesh: las seis caras compartirian material y siempre
            // se veria el mismo numero. Nuestro cubo tiene una submesh por cara con sus UVs derechas.
            cubeMesh = BuildCubeMesh();
            go.AddComponent<MeshFilter>().sharedMesh = cubeMesh;
            cube = go.transform;
            cubeRenderer = go.AddComponent<MeshRenderer>();
            cubeRenderer.shadowCastingMode = ShadowCastingMode.Off;
            cubeRenderer.receiveShadows = false;

            // Unlit mantiene los colores del pixel art intactos aunque el mapa tenga otra luz.
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Texture");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null) { Debug.LogError("Dice3DView: no se encontro ningun shader valido."); return; }

            // Nuestro cubo tiene una submesh por cara en el mismo orden que FaceNormals y sus UVs
            // ya estan orientadas desde fuera, asi que cada material va directo a su submesh.
            Mesh mesh = cubeMesh;
            var materials = new Material[mesh.subMeshCount];

            faceMaterials = new Material[6];
            faceTextures = new Texture2D[6];
            for (int i = 0; i < 6; i++)
            {
                faceTextures[i] = BuildFaceTexture(i, false, false);
                var mat = new Material(shader);
                mat.name = "Cara3D_" + (i + 1);
                mat.mainTexture = faceTextures[i];
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0f);
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
                faceMaterials[i] = mat;
            }

            for (int f = 0; f < 6 && f < materials.Length; f++) materials[f] = faceMaterials[f];
            cubeRenderer.sharedMaterials = materials;
        }

        // Cubo de 6 submeshes (una por cara) en el mismo orden que FaceNormals: 0=+Z, 1=+X,
        // 2=-Z, 3=-X, 4=+Y, 5=-Y. Cada cara tiene 4 vertice propios para que sus UVs sean independientes.
        static Mesh BuildCubeMesh()
        {
            const float h = 0.5f;
            var vertices = new Vector3[24];
            var normals = new Vector3[24];
            var uvs = new Vector2[24];
            for (int f = 0; f < 6; f++)
            {
                Vector3 n = FaceNormals[f];
                Vector3 up = FaceUps[f];
                Vector3 right = Vector3.Cross(up, n).normalized;
                int v = f * 4;
                // Esquina inferior izquierda, inferior derecha, superior derecha, superior izquierda.
                Vector3[] corners =
                {
                    n * h - right * h - up * h, n * h + right * h - up * h,
                    n * h + right * h + up * h, n * h - right * h + up * h
                };
                Vector2[] uv = { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
                for (int i = 0; i < 4; i++) { vertices[v + i] = corners[i]; normals[v + i] = n; uvs[v + i] = uv[i]; }
            }
            var mesh = new Mesh { name = "Dado3D_6Caras", vertices = vertices, normals = normals, uv = uvs };
            mesh.subMeshCount = 6;
            for (int f = 0; f < 6; f++)
            {
                int v = f * 4;
                mesh.SetTriangles(new[] { v, v + 1, v + 2, v, v + 2, v + 3 }, f);
            }
            mesh.RecalculateBounds();
            return mesh;
        }

        void BuildLight(int layer)
        {
            var lightGo = new GameObject("LuzDado");
            lightGo.transform.SetParent(transform, false);
            dieLight = lightGo.AddComponent<Light>();
            dieLight.type = LightType.Point;
            dieLight.color = new Color32(0xFF, 0xE8, 0xC0, 255);
            dieLight.intensity = 2f;
            dieLight.range = 3f;
            dieLight.shadows = LightShadows.None;
            if (layer != 0) dieLight.cullingMask = 1 << layer;   // no ilumina el mapa
        }

        void BuildParticles()
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Unlit/Transparent");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) return;

            particleTexture = BuildStarTexture();
            particleMaterial = new Material(shader);
            particleMaterial.name = "PolvoEstrellas";
            particleMaterial.mainTexture = particleTexture;
            particleMaterial.color = Color.white;
            particleMaterial.renderQueue = (int)RenderQueue.Transparent;

            particles = new Transform[ParticleCount];
            particleDirections = new Vector3[ParticleCount];
            particleSizes = new float[ParticleCount];
            particleSpin = new float[ParticleCount];
            for (int i = 0; i < ParticleCount; i++)
            {
                var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
                quad.name = "Estrella" + (i + 1);
                quad.transform.SetParent(transform, false);
                var col = quad.GetComponent<Collider>();
                if (col != null) col.enabled = false;
                var mr = quad.GetComponent<MeshRenderer>();
                if (mr != null)
                {
                    mr.sharedMaterial = particleMaterial;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;
                }
                particles[i] = quad.transform;
                float angle = (i / (float)ParticleCount) * Mathf.PI * 2f + UnityEngine.Random.Range(-0.25f, 0.25f);
                particleDirections[i] = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
                particleSizes[i] = UnityEngine.Random.Range(0.10f, 0.19f);
                particleSpin[i] = UnityEngine.Random.value < 0.5f ? -1f : 1f;
                quad.SetActive(false);
            }
        }

        // ---------------- Texturas pixel art ----------------

        static Texture2D NewTexture(int size, string name)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false); // sin mipmaps
            tex.name = name;
            tex.filterMode = FilterMode.Point;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.anisoLevel = 0;
            return tex;
        }

        Texture2D BuildFaceTexture(int face, bool flipU, bool flipV)
        {
            var px = new Color32[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int edge = Mathf.Min(Mathf.Min(x, N - 1 - x), Mathf.Min(y, N - 1 - y));
                    Color32 c;
                    if (edge < 3) c = WoodDark;                       // cantos de madera
                    else if (edge < 7) c = edge < 4 ? Gold : Orange;  // marco dorado
                    else
                    {
                        c = kind == Kind.Order ? Cloth : Wood;
                        int dither = ((x / 4 + y / 4) & 1) == 0 ? 0 : 1;
                        if (dither == 0)
                            c = new Color32((byte)Mathf.Max(0, c.r - 6), (byte)Mathf.Max(0, c.g - 6),
                                (byte)Mathf.Max(0, c.b - 6), 255);
                    }
                    px[y * N + x] = c;
                }

            // Clavos en las esquinas.
            for (int i = 0; i < 4; i++)
            {
                int cx = i < 2 ? 12 : N - 13;
                int cy = (i % 2) == 0 ? 12 : N - 13;
                Fill(px, cx - 3, cy - 3, 6, 6, Gold);
                Fill(px, cx - 1, cy - 1, 2, 2, Ink);
            }

            if (kind == Kind.Order) DrawPips(px, face + 1);
            else DrawMovement(px, face);

            var tex = NewTexture(N, "Cara" + (face + 1));
            tex.SetPixels32(FlipPixels(px, flipU, flipV));
            tex.Apply();
            return tex;
        }

        static Color32[] FlipPixels(Color32[] src, bool flipU, bool flipV)
        {
            if (!flipU && !flipV) return src;
            var dst = new Color32[src.Length];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    int sx = flipU ? N - 1 - x : x;
                    int sy = flipV ? N - 1 - y : y;
                    dst[y * N + x] = src[sy * N + sx];
                }
            return dst;
        }

        static Texture2D BuildStarTexture()
        {
            const int S = 16;
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float dx = Mathf.Abs(x - 7.5f), dy = Mathf.Abs(y - 7.5f);
                    bool vertical = dx <= 1.5f && dy <= 7.5f;
                    bool horizontal = dy <= 1.5f && dx <= 7.5f;
                    bool core = dx <= 3.5f && dy <= 3.5f;
                    px[y * S + x] = (vertical || horizontal || core)
                        ? (core ? Gold : Orange) : new Color32(0, 0, 0, 0);
                }
            var tex = NewTexture(S, "Polvo");
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        static void Fill(Color32[] px, int x0, int y0, int w, int h, Color32 color)
        {
            for (int y = Mathf.Max(0, y0); y < Mathf.Min(N, y0 + h); y++)
                for (int x = Mathf.Max(0, x0); x < Mathf.Min(N, x0 + w); x++)
                    px[y * N + x] = color;
        }

        static void Disc(Color32[] px, int cx, int cy, int radius, Color32 color)
        {
            int r2 = radius * radius;
            for (int y = cy - radius; y <= cy + radius; y++)
                for (int x = cx - radius; x <= cx + radius; x++)
                {
                    int dx = x - cx, dy = y - cy;
                    if (dx * dx + dy * dy <= r2 && x >= 0 && y >= 0 && x < N && y < N)
                        px[y * N + x] = color;
                }
        }

        static void Ring(Color32[] px, int cx, int cy, int outer, int inner, Color32 color)
        {
            int o2 = outer * outer, i2 = inner * inner;
            for (int y = cy - outer; y <= cy + outer; y++)
                for (int x = cx - outer; x <= cx + outer; x++)
                {
                    int dx = x - cx, dy = y - cy;
                    int d2 = dx * dx + dy * dy;
                    if (d2 <= o2 && d2 >= i2 && x >= 0 && y >= 0 && x < N && y < N)
                        px[y * N + x] = color;
                }
        }

        static void DrawPips(Color32[] px, int value)
        {
            const int L = 36, C = 64, R = 92;
            Vector2Int[][] layouts =
            {
                new[] { new Vector2Int(C, C) },
                new[] { new Vector2Int(L, R), new Vector2Int(R, L) },
                new[] { new Vector2Int(L, R), new Vector2Int(C, C), new Vector2Int(R, L) },
                new[] { new Vector2Int(L, R), new Vector2Int(R, R), new Vector2Int(L, L), new Vector2Int(R, L) },
                new[] { new Vector2Int(L, R), new Vector2Int(R, R), new Vector2Int(C, C), new Vector2Int(L, L), new Vector2Int(R, L) },
                new[] { new Vector2Int(L, R), new Vector2Int(R, R), new Vector2Int(L, C), new Vector2Int(R, C), new Vector2Int(L, L), new Vector2Int(R, L) }
            };
            int index = Mathf.Clamp(value - 1, 0, 5);
            Color32 accent = PipAccents[index];
            foreach (var p in layouts[index])
            {
                Disc(px, p.x, p.y, 12, WoodDark);
                Disc(px, p.x, p.y, 10, Ink);
                Disc(px, p.x - 3, p.y + 3, 3, accent);
            }
        }

        static void DrawMovement(Color32[] px, int face)
        {
            if (face < 4)
            {
                string[] rows = face == 0 ? DigitRows1 : face == 1 ? DigitRows2 : face == 2 ? DigitRows3 : DigitRows4;
                DrawGlyph(px, rows, 3, -3, 6, WoodDark);   // sombra
                DrawGlyph(px, rows, 0, 0, 6, Gold);        // numero (ahora con su color)
                Fill(px, 22, 18, 84, 3, Orange);
                Fill(px, 22, N - 21, 84, 3, Orange);
            }
            else if (face == 4)
            {
                // Pierde turno: aspa roja sobre la madera.
                for (int y = 14; y < N - 14; y++)
                    for (int x = 14; x < N - 14; x++)
                    {
                        int d1 = Mathf.Abs(x - y);
                        int d2 = Mathf.Abs(x - (N - 1 - y));
                        int d = Mathf.Min(d1, d2);
                        if (d <= 7) px[y * N + x] = d <= 2 ? Orange : Red;
                    }
                Ring(px, N / 2, N / 2, 52, 47, Ink);
            }
            else
            {
                // Penalizacion de tiempo: reloj de arena pirata.
                Ring(px, N / 2, N / 2, 42, 34, Cloth);
                Disc(px, N / 2, N / 2, 33, WoodDark);
                Fill(px, N / 2 - 3, N / 2 - 2, 6, 26, Cloth);
                Fill(px, N / 2, N / 2 - 2, 22, 6, Red);
                Disc(px, N / 2, N / 2, 5, Gold);
                Disc(px, N / 2, N / 2 - 30, 3, Blue);
            }
        }

        static void DrawGlyph(Color32[] px, string[] rows, int ox, int oy, int scale, Color32 color)
        {
            int left = (N - 5 * scale) / 2 + ox;
            int bottom = (N - 7 * scale) / 2 + oy;
            for (int r = 0; r < rows.Length; r++)
                for (int c = 0; c < rows[r].Length; c++)
                    if (rows[r][c] == '#')
                        Fill(px, left + c * scale, bottom + (6 - r) * scale, scale, scale, color);
        }

        // ---------------- Cara visible y animacion ----------------

        // Deja quieta la cara indicada mirando a la camara. Trabajamos en espacio local de la camara:
        // el cubo esta delante (local +Z), asi que la cara visible es la que tiene la normal hacia atras
        // (Vector3.back). Alineamos esa normal y luego giramos alrededor de ella para que el dibujo quede derecho.
        static Quaternion FaceToCamera(int face)
        {
            Vector3 normal = FaceNormals[face];
            Vector3 upHint = FaceUps[face];
            Quaternion q = Quaternion.FromToRotation(normal, Vector3.back);
            Vector3 up = Vector3.ProjectOnPlane(q * upHint, Vector3.back);
            if (up.sqrMagnitude < 0.0001f) up = Vector3.up;
            float twist = Vector3.SignedAngle(up.normalized, Vector3.up, Vector3.back);
            return Quaternion.AngleAxis(twist, Vector3.back) * q;
        }

        public void ShowFace(int face)
        {
            if (disposed || cube == null) return;
            CurrentFace = Mathf.Clamp(face, 0, 5);
            cube.localRotation = FaceToCamera(CurrentFace);
        }

        // Lanza el dado. Si ya esta rodando ignora la peticion y devuelve null.
        public Coroutine Roll(int finalFace, Action finished = null)
        {
            if (disposed || rolling) return null;
            finalFace = Mathf.Clamp(finalFace, 0, 5);
            return StartCoroutine(RollRoutine(finalFace, finished));
        }

        IEnumerator RollRoutine(int finalFace, Action finished)
        {
            rolling = true;
            Quaternion target = FaceToCamera(finalFace);
            float dx = UnityEngine.Random.Range(720f, 1080f) * (UnityEngine.Random.value < 0.5f ? -1f : 1f);
            float dy = UnityEngine.Random.Range(540f, 900f) * (UnityEngine.Random.value < 0.5f ? -1f : 1f);
            float dz = UnityEngine.Random.Range(360f, 720f) * (UnityEngine.Random.value < 0.5f ? -1f : 1f);

            // Fase 1: giros en tres ejes con desaceleracion cubica y salto parabolico.
            for (float t = 0f; t < SpinDuration;)
            {
                if (disposed) yield break;
                float dt = Mathf.Max(0.0001f, Time.unscaledDeltaTime);
                t += dt;
                float k = Mathf.Clamp01(t / SpinDuration);
                float remain = 1f - EaseOutCubic(k);
                if (cube != null) cube.localRotation = Quaternion.Euler(dx * remain, dy * remain, dz * remain) * target;
                pulse = 1f + 0.14f * Mathf.Sin(k * Mathf.PI);
                jumpOffset = Mathf.Sin(Mathf.Min(1f, k * 1.12f) * Mathf.PI) * baseScale * 0.55f * (1f - 0.3f * k);
                yield return null;
            }

            if (disposed) yield break;
            if (cube != null) cube.localRotation = target;
            SpawnParticles();

            // Fase 2: aterriza, se aplasta un instante y rebota antes de asentarse.
            for (float t = 0f; t < BounceDuration;)
            {
                if (disposed) yield break;
                float dt = Mathf.Max(0.0001f, Time.unscaledDeltaTime);
                t += dt;
                float k = Mathf.Clamp01(t / BounceDuration);
                jumpOffset = (-0.05f + 0.15f * Mathf.Sin(k * Mathf.PI)) * baseScale * (1f - 0.2f * k);
                pulse = 1f + 0.09f * Mathf.Sin(k * Mathf.PI) - 0.05f * (1f - k);
                yield return null;
            }

            if (disposed) yield break;
            jumpOffset = 0f;
            pulse = 1f;
            if (cube != null) cube.localRotation = target;
            CurrentFace = finalFace;
            rolling = false;
            if (finished != null) finished();
        }

        static float EaseOutCubic(float t) { t = 1f - t; return 1f - t * t * t; }

        void SpawnParticles()
        {
            if (particles == null) return;
            particleAge = 0f;
            particlesActive = true;
            ApplyVisibility();
        }

        void HideParticles()
        {
            particlesActive = false;
            ApplyVisibility();
        }

        // Apagamos los hijos, no el GameObject del componente: asi las corrutinas siguen vivas aunque
        // el dado se oculte a mitad de una tirada (por ejemplo al abrir un modal).
        void ApplyVisibility()
        {
            if (cube != null) cube.gameObject.SetActive(visible);
            if (dieLight != null) dieLight.gameObject.SetActive(visible);
            if (particles == null) return;
            for (int i = 0; i < particles.Length; i++)
                if (particles[i] != null) particles[i].gameObject.SetActive(visible && particlesActive);
        }

        void UpdateParticles()
        {
            if (particles == null) return;
            float f = Mathf.Clamp01(particleAge / ParticleDuration);
            if (particleMaterial != null)
                particleMaterial.color = new Color(1f, 1f, 1f, 1f - f * f);
            for (int i = 0; i < particles.Length; i++)
            {
                if (particles[i] == null) continue;
                float radius = baseScale * (0.42f + 0.75f * f);
                Vector3 dir = particleDirections[i];
                particles[i].localPosition = new Vector3(dir.x * radius,
                    dir.y * radius + f * baseScale * 0.35f, -baseScale * 0.45f);
                particles[i].localRotation = Quaternion.Euler(0f, 0f, particleSpin[i] * f * 180f);
                particles[i].localScale = Vector3.one * baseScale * particleSizes[i] * (1f - 0.35f * f);
            }
        }

        // Se ejecuta tarde para leer siempre la camara ya actualizada por GameController (puede cambiar
        // entre ortografica y perspectiva durante una partida).
        void LateUpdate()
        {
            if (disposed || cam == null || cube == null) return;
            float near = Mathf.Max(0.01f, cam.nearClipPlane);
            float far = Mathf.Max(near + 2f, cam.farClipPlane);
            float visibleHeight;
            if (cam.orthographic)
            {
                // En ortografica el tamano no depende de la distancia, pero alejamos el cubo lo suficiente
                // para que su mitad trasera no quede detras del near clip cuando orthographicSize es grande.
                visibleHeight = 2f * Mathf.Max(0.1f, cam.orthographicSize);
                baseScale = visibleHeight * 0.27f;
                float required = near + baseScale * 1.1f;
                float maxDistance = Mathf.Max(far * 0.8f, required + 0.5f);
                distance = Mathf.Clamp(Mathf.Max(distance, required), required, maxDistance);
            }
            else
            {
                distance = Mathf.Clamp(distance, near + 0.3f, far * 0.8f);
                visibleHeight = 2f * distance * Mathf.Tan(Mathf.Clamp(cam.fieldOfView, 1f, 179f) * 0.5f * Mathf.Deg2Rad);
                baseScale = visibleHeight * 0.27f;
            }
            cube.localScale = Vector3.one * (baseScale * Mathf.Max(0.1f, pulse));
            transform.localPosition = new Vector3(0f, visibleHeight * 0.12f + jumpOffset, distance);

            if (dieLight != null)
            {
                dieLight.transform.localPosition = new Vector3(-0.75f, 0.95f, 0.85f) * baseScale;
                dieLight.range = Mathf.Max(1.2f, baseScale * 6f);
            }

            if (particlesActive)
            {
                particleAge += Mathf.Max(0f, Time.unscaledDeltaTime);
                UpdateParticles();
                if (particleAge >= ParticleDuration) HideParticles();
            }
        }

        public void SetVisible(bool value)
        {
            if (disposed) return;
            visible = value;
            ApplyVisibility();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            rolling = false;
            HideParticles();
            StopAllCoroutines();

            if (faceMaterials != null)
                for (int i = 0; i < faceMaterials.Length; i++) DestroyObjectSafe(faceMaterials[i]);
            if (faceTextures != null)
                for (int i = 0; i < faceTextures.Length; i++) DestroyObjectSafe(faceTextures[i]);
            DestroyObjectSafe(particleMaterial);
            DestroyObjectSafe(particleTexture);
            DestroyObjectSafe(cubeMesh);
            faceMaterials = null;
            cubeMesh = null;
            faceTextures = null;
            particleMaterial = null;
            particleTexture = null;
            particles = null;
            cube = null;
            cubeRenderer = null;
            dieLight = null;
            cam = null;
            DestroyObjectSafe(gameObject);
        }

        // En play mode Destroy se diferencia al final del frame; DestroyImmediate solo se usa fuera de play.
        static void DestroyObjectSafe(UnityEngine.Object obj)
        {
            if (obj == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(obj);
            else UnityEngine.Object.DestroyImmediate(obj);
        }

        void OnDestroy() { Dispose(); }
    }
}
