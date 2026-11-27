using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using RobaColores.Game.Core;
using RobaColores.Map;
using static RobaColores.Map.Editor.MapAtlasGenerator;

namespace RobaColores.Map.Editor
{
    // Genera los tres mapas nuevos del pack. MapaA se referencia desde MapCatalog pero NUNCA
    // se regenera ni se sobrescribe: sus cambios sin confirmar se respetan.
    // Los tres comparten la topologia equilibrada de MapALayoutBalanced (7 nodos, 6 rutas),
    // con posiciones/curvas distintas cada uno.
    public static class MapPackGenerator
    {
        const float GroundTop = 1f;
        const float WaterTop = 0.4f;
        const string AtlasMaterialPath = "Assets/Map/Materials/MapAtlas.mat";
        const string PropsDir = "Assets/Map/Prefabs/Props/";
        const string TileDir = "Assets/Map/Prefabs/PathTiles/";
        const string CameraPrefabPath = "Assets/Map/Prefabs/IsoPreviewCamera.prefab";

        enum Kind { Water, Sand, Grass, Rock, Wood, Parchment, Gold }
        enum Theme { Volcan, Hielo, Selva }

        struct Area
        {
            public int OriginX, OriginZ, Width, Depth;
        }

        sealed class MapSpec
        {
            public string Id;
            public Theme Theme;
            public Color Tint;
            public int Seed;
            public float CameraSize = 20f;
            public MapALayoutVariant.Params Layout;
        }

        sealed class Ctx
        {
            public Transform root;
            public Transform deco;
            public MapSpec spec;
            public Layout layout;
            public Area area;
            public List<Vector2> pathPts;
            public Kind[,] kinds;
            public System.Random rng;

            public Theme Theme { get { return spec.Theme; } }
        }

        static readonly string[] Junctions = { "A1", "C1", "A2", "C2", "X" };

        [MenuItem("Roba Colores/Fase 3 - Generar los 4 mapas")]
        public static void Run()
        {
            EnsureFolder("Assets/Resources", "Maps");
            EnsureFolder("Assets/Map", "Meshes");
            EnsureFolder("Assets/Map", "Materials");
            EnsureFolder("Assets/Map", "Scenes");
            EnsureFolder("Assets/Map", "Prefabs");

            var specs = Specs();
            for (int i = 0; i < specs.Count; i++) Generate(specs[i]);

            ReportExistingMapA();
            AssetDatabase.SaveAssets();
            Debug.Log("Pack generado: MapaVolcan, MapaHielo y MapaSelva. MapaA intacto.");
        }

        static List<MapSpec> Specs()
        {
            var specs = new List<MapSpec>();

            // Volcan: isla circular con crater de lava; los carriles hacen doble S.
            specs.Add(new MapSpec
            {
                Id = MapCatalog.MapaVolcan,
                Theme = Theme.Volcan,
                Seed = 2107,
                CameraSize = 28.5f,
                Tint = new Color(1f, 0.58f, 0.42f, 1f),
                Layout = new MapALayoutVariant.Params
                {
                    CenterX = 32f, StartZ = 4f, FinishZ = 58f,
                    LaneSpacing = 11f, Row1 = 14f, Waves = 3
                }
            });

            // Hielo: archipelago ancho en espejo, con fiordos y carriles en arco muy abierto.
            specs.Add(new MapSpec
            {
                Id = MapCatalog.MapaHielo,
                Theme = Theme.Hielo,
                Seed = 3301,
                CameraSize = 26f,
                Tint = new Color(0.62f, 0.82f, 1f, 1f),
                Layout = new MapALayoutVariant.Params
                {
                    CenterX = 34f, StartZ = 8f, FinishZ = 48f,
                    LaneSpacing = 23f, Row1 = 15f,
                    Mirror = true, Waves = 1
                }
            });

            // Selva: isla irregular inclinada, carriles en S y dosel elevado.
            specs.Add(new MapSpec
            {
                Id = MapCatalog.MapaSelva,
                Theme = Theme.Selva,
                Seed = 4409,
                CameraSize = 25f,
                Tint = new Color(0.55f, 0.88f, 0.58f, 1f),
                Layout = new MapALayoutVariant.Params
                {
                    CenterX = 32f, StartZ = 5f, FinishZ = 51f,
                    LaneSpacing = 18f, Row1 = 12f,
                    Waves = 2, RotationDeg = -10f
                }
            });

            return specs;
        }

        static void Generate(MapSpec spec)
        {
            var def = MapCatalog.Get(spec.Id);
            string meshDir = "Assets/Map/Meshes/" + spec.Id;

            // Solo se limpian los assets de ESTE mapa; nunca los de MapaA.
            AssetDatabase.DeleteAsset(meshDir);
            EnsureFolder("Assets/Map/Meshes", spec.Id);

            var material = CreateThemeMaterial(spec);
            if (material == null) return;
            var layout = MapALayoutVariant.BuildVariant(spec.Layout);

            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var root = new GameObject(spec.Id);

            var pathPts = CollectPathPoints(layout);
            var c = new Ctx
            {
                root = root.transform,
                spec = spec,
                layout = layout,
                area = ComputeArea(pathPts, 14f),
                pathPts = pathPts,
                rng = new System.Random(spec.Seed)
            };

            c.kinds = BuildTerrain(c, material, meshDir);
            var tiles = BuildPath(root.transform, layout, spec.Seed);
            var board = root.AddComponent<MapBoard>();
            board.SetTiles(tiles);

            Decorate(c);
            SetupLightAndCamera(root.transform, c.area, spec.CameraSize);

            Report(spec, layout, board);

            string resourcesPath = "Assets/Resources/Maps/" + spec.Id + ".prefab";
            string prefabsPath = "Assets/Map/Prefabs/" + spec.Id + ".prefab";
            string scenePath = def != null ? def.ScenePath : "Assets/Map/Scenes/" + spec.Id + ".unity";

            // Primero copia suelta en Map/Prefabs (aun es un GameObject de escena), despues
            // conectamos la raiz al prefab de Resources que usa el runtime.
            PrefabUtility.SaveAsPrefabAsset(root, prefabsPath);
            PrefabUtility.SaveAsPrefabAssetAndConnect(root, resourcesPath, InteractionMode.AutomatedAction);
            EditorSceneManager.SaveScene(scene, scenePath);
        }

        static void EnsureFolder(string parent, string name)
        {
            string path = parent + "/" + name;
            if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(parent, name);
        }

        static Material CreateThemeMaterial(MapSpec spec)
        {
            var source = AssetDatabase.LoadAssetAtPath<Material>(AtlasMaterialPath);
            if (source == null)
            {
                Debug.LogError("No se encontro el material del atlas: " + AtlasMaterialPath);
                return null;
            }

            var material = new Material(source) { name = "Tema" + spec.Theme };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", spec.Tint);
            if (material.HasProperty("_Color")) material.SetColor("_Color", spec.Tint);

            string path = "Assets/Map/Materials/Tema" + spec.Theme + ".mat";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        // Incluye los arcos de los carriles: sin esto, los caminos mas curvos (Hielo) se saldrian
        // del marco de terreno.
        static Area ComputeArea(List<Vector2> pathPts, float margin)
        {
            float minX = float.PositiveInfinity, maxX = float.NegativeInfinity;
            float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
            foreach (var p in pathPts)
            {
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                minZ = Mathf.Min(minZ, p.y); maxZ = Mathf.Max(maxZ, p.y);
            }

            var area = new Area();
            area.OriginX = Mathf.FloorToInt(minX - margin);
            area.OriginZ = Mathf.FloorToInt(minZ - margin);
            area.Width = Mathf.CeilToInt(maxX + margin) - area.OriginX;
            area.Depth = Mathf.CeilToInt(maxZ + margin) - area.OriginZ;
            return area;
        }

        static List<Vector2> CollectPathPoints(Layout layout)
        {
            var result = new List<Vector2>();
            foreach (var e in layout.edges)
                for (int i = 0; i < e.pts.Count; i += 2) result.Add(e.pts[i]);
            return result;
        }

        // ---------------- Terreno en chunks ----------------

        static Kind[,] BuildTerrain(Ctx c, Material material, string meshDir)
        {
            var kinds = new Kind[c.area.Width, c.area.Depth];
            var chunks = new Dictionary<Vector2Int, VoxelMeshBuilder>();

            for (int x = -1; x <= c.area.Width; x++)
                for (int z = -1; z <= c.area.Depth; z++)
                {
                    bool frame = x < 0 || x >= c.area.Width || z < 0 || z >= c.area.Depth;
                    float wx = c.area.OriginX + x + 0.5f;
                    float wz = c.area.OriginZ + z + 0.5f;
                    Kind k = frame ? Kind.Wood : ClassifyCell(x, z, wx, wz, c);
                    if (!frame) kinds[x, z] = k;

                    int cx = Mathf.Clamp(x, 0, c.area.Width - 1) / 16;
                    int cz = Mathf.Clamp(z, 0, c.area.Depth - 1) / 16;
                    var key = new Vector2Int(cx, cz);
                    VoxelMeshBuilder b;
                    if (!chunks.TryGetValue(key, out b)) chunks[key] = b = new VoxelMeshBuilder();

                    float h = TerrainHeight(c, x, z, wx, wz, k);
                    switch (k)
                    {
                        case Kind.Water: b.Add(wx, -1.5f, wz, 1, h, 1, Water); break;
                        case Kind.Sand: b.Add(wx, 0, wz, 1, h, 1, Sand); break;
                        case Kind.Grass: b.Add(wx, 0, wz, 1, h, 1, GrassTop, GrassSide); break;
                        case Kind.Rock: b.Add(wx, 0, wz, 1, h, 1, Rock); break;
                        case Kind.Parchment: b.Add(wx, 0, wz, 1, h, 1, Parchment); break;
                        case Kind.Gold: b.Add(wx, 0, wz, 1, h, 1, Gold); break;
                        default: b.Add(wx, 0, wz, 1, h, 1, Planks); break;
                    }
                }

            var terreno = new GameObject("Terreno").transform;
            terreno.SetParent(c.root, false);
            foreach (var kv in chunks)
            {
                string name = "Terreno_" + kv.Key.x + "_" + kv.Key.y;
                var mesh = kv.Value.ToMesh(name);
                string path = meshDir + "/" + name + ".asset";
                AssetDatabase.DeleteAsset(path);
                AssetDatabase.CreateAsset(mesh, path);

                var go = new GameObject(name);
                go.transform.SetParent(terreno, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = material;
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
            }
            return kinds;
        }

        static float DistanceToPath(Ctx c, Vector2 p)
        {
            float d = float.MaxValue;
            foreach (var q in c.pathPts) d = Mathf.Min(d, (q - p).sqrMagnitude);
            return Mathf.Sqrt(d);
        }

        // Silueta propia de cada isla: el terreno deja de ser solo un acolchado del camino.
        // El camino, INICIO, META y los cruces siempre quedan sobre tierra firme.
        static bool IslandMask(Ctx c, float wx, float wz)
        {
            float cx = c.area.OriginX + c.area.Width * 0.5f;
            float cz = c.area.OriginZ + c.area.Depth * 0.5f;
            float nx = (wx - cx) / Mathf.Max(6f, c.area.Width * 0.35f);
            float nz = (wz - cz) / Mathf.Max(8f, c.area.Depth * 0.42f);
            float ang = Mathf.Atan2(nz, nx);

            switch (c.Theme)
            {
                case Theme.Volcan:
                    // Crater: anillo de roca con borde irregular y centro de lava.
                    return nx * nx + nz * nz < 1.05f + 0.10f * Mathf.Sin(5f * ang);
                case Theme.Hielo:
                    // Fiordos: cortes diagonales que rompen el borde de la banquisa.
                    float fiord = Mathf.Sin((wx + wz * 0.35f) * 0.28f);
                    return nx * nx + nz * nz < 1.0f && fiord > -0.72f;
                default:
                    // Isla selvatica lobulada, con una ensenada profunda.
                    float coast = 0.92f + 0.13f * Mathf.Sin(3f * ang + 0.6f)
                                        + 0.07f * Mathf.Sin(7f * ang - 1.2f);
                    return nx * nx + nz * nz < coast * coast;
            }
        }

        static Kind ClassifyCell(int gx, int gz, float wx, float wz, Ctx c)
        {
            var p = new Vector2(wx, wz);
            if (Vector2.Distance(p, c.layout.nodes["M"]) < 3.5f) return Kind.Gold;   // plataforma de META
            if (Vector2.Distance(p, c.layout.nodes["S"]) < 4f) return Kind.Wood;      // muelle de INICIO

            float d = DistanceToPath(c, p);
            if (d <= 1.6f) return Kind.Sand;                                          // cinta del camino
            foreach (var j in Junctions)
                if (Vector2.Distance(c.layout.nodes[j], p) <= 2.7f) return Kind.Sand; // plazas

            float n = Noise(gx, gz);
            if (!IslandMask(c, wx, wz) && d > 3.2f) return Kind.Water;

            switch (c.Theme)
            {
                case Theme.Volcan:
                    float cx = c.area.OriginX + c.area.Width * 0.5f;
                    float cz = c.area.OriginZ + c.area.Depth * 0.5f;
                    float crater = Vector2.Distance(p, new Vector2(cx, cz));
                    if (crater < 7f || (n > 0.82f && d > 4f)) return Kind.Gold;       // lava del crater
                    return Kind.Rock;                                                // roca volcanica
                case Theme.Hielo:
                    if (d <= 3.4f || n > 0.40f) return Kind.Parchment;                // hielo / banco de hielo
                    return Kind.Water;                                               // mar helado
                default:
                    if (n > 0.93f && d > 6f) return Kind.Water;                       // charcas
                    return Kind.Grass;
            }
        }

        // Altura de cada bloque de terreno. El camino se deja a 1 para que las casillas no queden
        // enterradas; fuera de el, cada tema tiene relieve propio.
        static float TerrainHeight(Ctx c, int gx, int gz, float wx, float wz, Kind k)
        {
            if (k == Kind.Water) return 1.9f;                 // sigue entrando en Add() con base -1.5
            var p = new Vector2(wx, wz);
            if (DistanceToPath(c, p) <= 3.2f) return 1f;
            float n = Noise(gx, gz);
            switch (c.Theme)
            {
                case Theme.Volcan:
                    return k == Kind.Gold ? 1f : 1f + (n > 0.62f ? 1.2f : n > 0.3f ? 0.6f : 0.25f);
                case Theme.Hielo:
                    return 1f + (n > 0.72f ? 1.8f : n > 0.48f ? 0.9f : 0.2f);
                default:
                    return 1f + (n > 0.8f ? 0.8f : n > 0.55f ? 0.4f : 0.15f);
            }
        }

        static float Noise(int x, int z)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393) ^ (uint)(z * 668265263);
                h ^= h >> 13;
                h *= 1274126177u;
                h ^= h >> 16;
                return (h & 0xffff) / 65535f;
            }
        }

        // ---------------- Camino y tablero ----------------

        static List<PathTile> BuildPath(Transform parent, Layout layout, int seed)
        {
            var camino = new GameObject("Camino").transform;
            camino.SetParent(parent, false);

            // Distancia en casillas desde INICIO (Dijkstra sobre pesos, no sobre longitud fisica).
            var dist = new Dictionary<string, int>();
            foreach (var n in layout.nodes.Keys) dist[n] = int.MaxValue;
            dist["S"] = 0;
            for (int iter = 0; iter < layout.nodes.Count; iter++)
                foreach (var e in layout.edges)
                {
                    if (dist[e.a] != int.MaxValue && dist[e.a] + e.weight < dist[e.b]) dist[e.b] = dist[e.a] + e.weight;
                    if (dist[e.b] != int.MaxValue && dist[e.b] + e.weight < dist[e.a]) dist[e.a] = dist[e.b] + e.weight;
                }

            var rng = new System.Random(seed);
            var usage = new int[7];
            var nodeColor = new Dictionary<string, PathTileColor>();
            foreach (var n in layout.nodes.Keys) nodeColor[n] = PickColor(rng, usage, -1, -1);

            var all = new List<PathTile>();
            var nodeTiles = new Dictionary<string, PathTile>();
            foreach (var e in layout.edges)
            {
                if (!nodeTiles.ContainsKey(e.a))
                    nodeTiles[e.a] = PlaceTile(camino, all, layout.nodes[e.a], MapAGeometry.Tangent(e.pts, 0),
                                               nodeColor[e.a], dist[e.a], e.a);
                if (!nodeTiles.ContainsKey(e.b))
                    nodeTiles[e.b] = PlaceTile(camino, all, layout.nodes[e.b], MapAGeometry.Tangent(e.pts, e.pts.Count - 1),
                                               nodeColor[e.b], dist[e.b], e.b);

                var chain = new List<PathTile> { nodeTiles[e.a] };
                int prev = (int)nodeColor[e.a];
                int interior = e.weight - 1;
                for (int k = 1; k <= interior; k++)
                {
                    int next = k == interior ? (int)nodeColor[e.b] : -1;
                    var color = PickColor(rng, usage, prev, next);
                    prev = (int)color;
                    int idx = Mathf.Min(dist[e.a] + k, dist[e.b] + e.weight - k);
                    float d = k * e.length / e.weight;
                    int pi = MapAGeometry.IndexAtLength(e.pts, d);
                    chain.Add(PlaceTile(camino, all, e.pts[pi], MapAGeometry.Tangent(e.pts, pi), color, idx, null));
                }
                chain.Add(nodeTiles[e.b]);
                for (int i = 0; i < chain.Count - 1; i++) chain[i].AddNext(chain[i + 1]);
            }

            int maxIndex = dist["M"];
            foreach (var t in all)
            {
                float progress = (float)t.Index / maxIndex;
                var difficulty = progress < 0.34f ? Difficulty.Facil
                               : progress < 0.67f ? Difficulty.Intermedio
                               : Difficulty.Dificil;
                t.ConfigureBoard(t.TileId, t.NodeName, t == nodeTiles["S"], t == nodeTiles["M"], difficulty);
            }
            return all;
        }

        static PathTileColor PickColor(System.Random rng, int[] usage, int avoidA, int avoidB)
        {
            int best = -1, bestUse = int.MaxValue;
            var order = new List<int> { 0, 1, 2, 3, 4, 5, 6 };
            for (int i = order.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                int tmp = order[i]; order[i] = order[j]; order[j] = tmp;
            }
            foreach (int col in order)
            {
                if (col == avoidA || col == avoidB) continue;
                if (usage[col] < bestUse) { best = col; bestUse = usage[col]; }
            }
            usage[best]++;
            return (PathTileColor)best;
        }

        static PathTile PlaceTile(Transform parent, List<PathTile> all, Vector2 p, Vector2 tangent,
                                  PathTileColor color, int index, string nodeName)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(TileDir + "Casilla_" + color + ".prefab");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            go.name = "Casilla_" + index.ToString("000") + "_" + color + (nodeName != null ? "_" + nodeName : "");
            float yaw = Mathf.Atan2(-tangent.y, tangent.x) * Mathf.Rad2Deg;
            go.transform.SetPositionAndRotation(new Vector3(p.x, GroundTop, p.y), Quaternion.Euler(0, yaw, 0));
            var tile = go.GetComponent<PathTile>();
            tile.Set(color, index);
            tile.ConfigureBoard(all.Count, nodeName, false, false, Difficulty.Facil);
            all.Add(tile);
            return tile;
        }

        // ---------------- Decoracion ----------------

        static void Decorate(Ctx c)
        {
            c.deco = new GameObject("Decoracion").transform;
            c.deco.SetParent(c.root, false);

            var n = c.layout.nodes;
            Vector2 startForward = ((n["A1"] + n["C1"]) * 0.5f - n["S"]).normalized;
            Vector2 finishForward = (n["M"] - (n["A2"] + n["C2"]) * 0.5f).normalized;

            Place(c, "ArcoInicio", n["S"] - startForward * 3f, 0f);
            Place(c, "ArcoMeta", n["M"] + finishForward * 3f, 0f);

            // Un farol por interseccion, en el hueco libre entre las rutas que llegan.
            foreach (var j in Junctions)
            {
                var p = n[j];
                var dirs = IncidentDirections(c.layout, j);
                Vector2 best = Vector2.zero;
                float bestScore = -1f;
                for (int a = 0; a < 16; a++)
                {
                    float ang = a * Mathf.PI * 2f / 16f;
                    var dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                    float minAng = 180f;
                    foreach (var d in dirs) minAng = Mathf.Min(minAng, Vector2.Angle(dir, d));
                    if (minAng > bestScore) { bestScore = minAng; best = dir; }
                }
                Place(c, "Farol", p + best * 2.5f, 0f);
            }

            // Flechas hacia META en los tramos laterales (las mitades del cruce se omiten).
            foreach (var e in c.layout.edges)
            {
                if (e.a == "X" || e.b == "X") continue;
                int pi = MapAGeometry.IndexAtLength(e.pts, e.length * 0.5f + 1.05f);
                var t = MapAGeometry.Tangent(e.pts, pi);
                var side = new Vector2(-t.y, t.x);
                var pos = e.pts[pi] + side * 1.3f;
                Place(c, "Flecha", pos, Mathf.Atan2(-t.y, t.x) * Mathf.Rad2Deg, HeightAt(c, pos) + 0.01f);
            }

            ScatterThemeProps(c);
        }

        static List<Vector2> IncidentDirections(Layout layout, string node)
        {
            var res = new List<Vector2>();
            foreach (var e in layout.edges)
            {
                if (e.a == node) res.Add((e.pts[Mathf.Min(8, e.pts.Count - 1)] - e.pts[0]).normalized);
                else if (e.b == node)
                    res.Add((e.pts[Mathf.Max(e.pts.Count - 9, 0)] - e.pts[e.pts.Count - 1]).normalized);
            }
            return res;
        }

        static void ScatterThemeProps(Ctx c)
        {
            var plan = new List<KeyValuePair<string, int>>();
            switch (c.Theme)
            {
                case Theme.Volcan:
                    plan.Add(new KeyValuePair<string, int>("Montana", 3));
                    plan.Add(new KeyValuePair<string, int>("Roca", 7));
                    plan.Add(new KeyValuePair<string, int>("Farol", 4));   // antorchas
                    plan.Add(new KeyValuePair<string, int>("Caja", 2));
                    plan.Add(new KeyValuePair<string, int>("Calavera", 2));
                    break;
                case Theme.Hielo:
                    plan.Add(new KeyValuePair<string, int>("Roca", 6));    // icebergs
                    plan.Add(new KeyValuePair<string, int>("Montana", 4));
                    plan.Add(new KeyValuePair<string, int>("BarcoPirata", 2));
                    plan.Add(new KeyValuePair<string, int>("Ancla", 3));
                    plan.Add(new KeyValuePair<string, int>("Barril", 2));
                    plan.Add(new KeyValuePair<string, int>("Cofre", 1));
                    break;
                default:
                    plan.Add(new KeyValuePair<string, int>("Palmera", 8));
                    plan.Add(new KeyValuePair<string, int>("CuevaArco", 2));
                    plan.Add(new KeyValuePair<string, int>("Cofre", 3));
                    plan.Add(new KeyValuePair<string, int>("Calavera", 2));
                    plan.Add(new KeyValuePair<string, int>("Roca", 2));
                    plan.Add(new KeyValuePair<string, int>("Barril", 1));
                    break;
            }

            int placed = 0;
            foreach (var item in plan)
            {
                bool wantWater = c.Theme == Theme.Hielo &&
                                 (item.Key == "BarcoPirata" || item.Key == "Ancla");
                for (int i = 0; i < item.Value; i++)
                {
                    var spot = FindSpot(c, RandomPoint(c), 3.2f, wantWater);
                    if (!spot.HasValue) continue;
                    float yaw = (float)(c.rng.NextDouble() * 360f);
                    var go = Place(c, item.Key, spot.Value, yaw,
                                   wantWater ? WaterTop + 0.03f : (float?)null);
                    if (go == null) continue;
                    if (item.Key == "BarcoPirata") Animate(go, 0.06f, 0.3f, 0f);
                    placed++;
                }
            }
            Debug.Log(c.spec.Id + ": " + placed + " props tematicos repartidos.");
        }

        static Vector2 RandomPoint(Ctx c)
        {
            double x = c.area.OriginX + 3 + c.rng.NextDouble() * Math.Max(1, c.area.Width - 6);
            double z = c.area.OriginZ + 3 + c.rng.NextDouble() * Math.Max(1, c.area.Depth - 6);
            return new Vector2((float)x, (float)z);
        }

        static Vector2? FindSpot(Ctx c, Vector2 preferred, float clearance, bool water)
        {
            if (IsFree(c, preferred, clearance, water)) return preferred;
            for (int ring = 1; ring <= 10; ring++)
            {
                float radius = ring * 1.8f;
                int samples = 8 + ring * 2;
                for (int i = 0; i < samples; i++)
                {
                    float ang = (float)(c.rng.NextDouble() * Math.PI * 2f);
                    var candidate = preferred + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * radius;
                    if (IsFree(c, candidate, clearance, water)) return candidate;
                }
            }
            return null;
        }

        static bool IsFree(Ctx c, Vector2 p, float clearance, bool water)
        {
            float gx = p.x - c.area.OriginX, gz = p.y - c.area.OriginZ;
            if (gx < 2 || gz < 2 || gx > c.area.Width - 3 || gz > c.area.Depth - 3) return false;

            int ix = Mathf.Clamp(Mathf.FloorToInt(gx), 0, c.area.Width - 1);
            int iz = Mathf.Clamp(Mathf.FloorToInt(gz), 0, c.area.Depth - 1);
            if ((c.kinds[ix, iz] == Kind.Water) != water) return false;
            if (Vector2.Distance(p, c.layout.nodes["S"]) < 5f) return false;
            if (Vector2.Distance(p, c.layout.nodes["M"]) < 5f) return false;

            float clearanceSq = clearance * clearance;
            foreach (var q in c.pathPts) if ((q - p).sqrMagnitude < clearanceSq) return false;
            return true;
        }

        static float HeightAt(Ctx c, Vector2 p)
        {
            int ix = Mathf.Clamp(Mathf.FloorToInt(p.x - c.area.OriginX), 0, c.area.Width - 1);
            int iz = Mathf.Clamp(Mathf.FloorToInt(p.y - c.area.OriginZ), 0, c.area.Depth - 1);
            var k = c.kinds[ix, iz];
            if (k == Kind.Water) return WaterTop;
            return TerrainHeight(c, ix, iz, c.area.OriginX + ix + 0.5f, c.area.OriginZ + iz + 0.5f, k);
        }

        static GameObject Place(Ctx c, string name, Vector2 p, float yaw, float? y = null)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PropsDir + name + ".prefab");
            if (prefab == null)
            {
                Debug.LogWarning("Falta el prop " + name + " en " + PropsDir);
                return null;
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, c.deco);
            float h = y ?? HeightAt(c, p);
            go.transform.SetPositionAndRotation(new Vector3(p.x, h, p.y), Quaternion.Euler(0, yaw, 0));
            return go;
        }

        static void Animate(GameObject go, float amplitude, float speed, float spin)
        {
            go.AddComponent<Bobbing>().Configure(amplitude, speed, spin);
            GameObjectUtility.SetStaticEditorFlags(go, 0);
        }

        // ---------------- Luz y camara ----------------

        static void SetupLightAndCamera(Transform parent, Area area, float cameraSize)
        {
            var lg = new GameObject("Sol");
            lg.transform.SetParent(parent, false);
            var light = lg.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            light.shadows = LightShadows.None;
            light.color = new Color(1f, 0.96f, 0.88f);
            lg.transform.rotation = Quaternion.Euler(50f, 30f, 0f);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.55f, 0.6f, 0.68f);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(CameraPrefabPath);
            var cam = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
            var camera = cam.GetComponent<Camera>();
            // Encuadre calibrado por mapa (ver MapCatalog.CameraSize): antes se usaba el area
            // acolchada y los mapas nuevos se veian entre un 30% y un 40% mas lejos que MapaA.
            camera.orthographicSize = Mathf.Max(20f, cameraSize);
            cam.transform.rotation = Quaternion.Euler(32f, 0f, 0f);
            cam.transform.position = new Vector3(area.OriginX + area.Width / 2f, 1f,
                                                 area.OriginZ + area.Depth / 2f)
                                     - cam.transform.forward * 60f;
        }

        // ---------------- Verificacion ----------------

        static void Report(MapSpec spec, Layout layout, MapBoard board)
        {
            var graph = board.BuildGraph();
            var steps = graph.RouteLengths();
            var geometric = MapARouteAnalyzer.Routes(layout);

            var sb = new StringBuilder();
            sb.AppendLine("== " + spec.Id + " ==");
            sb.AppendLine("casillas: " + board.Tiles.Count);
            sb.AppendLine("rutas (pasos): " + Join(steps));
            var lengthText = new StringBuilder();
            for (int i = 0; i < geometric.Count; i++)
            {
                if (i > 0) lengthText.Append(", ");
                lengthText.Append(geometric[i].length.ToString("F2"));
            }
            sb.AppendLine("rutas (longitud geometrica): " + lengthText);

            bool ok = steps.Count == 6 && geometric.Count == 6;
            if (ok)
            {
                for (int i = 1; i < steps.Count; i++) if (steps[i] != steps[0]) ok = false;
                for (int i = 1; i < geometric.Count; i++)
                    if (Mathf.Abs(geometric[i].length - geometric[0].length) > 0.5f) ok = false;
            }
            var problems = graph.Validate();
            if (problems.Count > 0)
            {
                ok = false;
                sb.AppendLine("problemas del tablero: " + string.Join(" | ", problems));
            }

            if (ok) Debug.Log(sb.ToString());
            else Debug.LogError(sb.ToString() + "ERROR: las seis rutas no son equidistantes.");
        }

        static void ReportExistingMapA()
        {
            var def = MapCatalog.Get(MapCatalog.MapaA);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(def.PrefabPath);
            if (prefab == null)
            {
                Debug.LogWarning("No se encontro " + def.PrefabPath + " (MapaA no se regenera).");
                return;
            }
            var board = prefab.GetComponent<MapBoard>();
            if (board == null)
            {
                Debug.LogWarning("MapaA no tiene componente MapBoard.");
                return;
            }
            Debug.Log("MapaA (referenciado, no regenerado): " + board.Tiles.Count +
                      " casillas; rutas (pasos): " + Join(board.BuildGraph().RouteLengths()));
        }

        static string Join(List<int> values)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(values[i]);
            }
            return sb.Length == 0 ? "(ninguna)" : sb.ToString();
        }
    }
}
