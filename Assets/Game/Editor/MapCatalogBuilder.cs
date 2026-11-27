using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using RobaColores.Game.Core;
using RobaColores.Game.Presentation;
using RobaColores.Map;

namespace RobaColores.Game.EditorTools
{
    // Crea un MapDefinition por cada mapa que exista como prefab y los registra en GameContent.maps (en este orden).
    // Mide las rutas de cada mapa: si no todas miden lo mismo, falla y no lo registra.
    public static class MapCatalogBuilder
    {
        struct Entry { public string prefab, id, name, description; public Color accent; }

        static readonly Entry[] Entries =
        {
            new Entry { prefab = "MapaA", id = "mapa_a", name = "Mapa A: Cruce de las Islas",
                description = "Dos carriles laterales y un cruce central en X.", accent = new Color32(0xF2, 0xC2, 0x30, 255) },
            new Entry { prefab = "MapaB", id = "mapa_b", name = "Mapa B: La Cadena",
                description = "Dos cruces en X seguidos: muchas rutas posibles.", accent = new Color32(0x3F, 0xAE, 0x4A, 255) },
            new Entry { prefab = "MapaC", id = "mapa_c", name = "Mapa C: El Gran Rombo",
                description = "Carriles largos por los lados y un solo cruce central.", accent = new Color32(0x8E, 0x4F, 0xBF, 255) },
        };

        [MenuItem("Roba Colores/Registrar mapas en el contenido")]
        public static void Run()
        {
            var content = AssetDatabase.LoadAssetAtPath<GameContent>("Assets/Game/Data/GameContent.asset");
            if (content == null) { Debug.LogError("Falta GameContent.asset."); return; }
            if (!AssetDatabase.IsValidFolder("Assets/Game/Data/Mapas")) AssetDatabase.CreateFolder("Assets/Game/Data", "Mapas");

            var maps = new List<MapDefinition>();
            foreach (var e in Entries)
            {
                string prefabPath = "Assets/Map/Prefabs/" + e.prefab + ".prefab";
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab == null) continue;

                var routes = RouteLengths(prefabPath);
                if (routes.Count == 0 || routes.Min() != routes.Max())
                {
                    Debug.LogError(e.prefab + ": las rutas no miden lo mismo (" + string.Join(", ", routes.Distinct().Select(r => r.ToString()).ToArray()) + "). No se registra.");
                    continue;
                }

                string path = "Assets/Game/Data/Mapas/" + e.prefab + ".asset";
                var def = AssetDatabase.LoadAssetAtPath<MapDefinition>(path);
                if (def == null) { def = ScriptableObject.CreateInstance<MapDefinition>(); AssetDatabase.CreateAsset(def, path); }
                def.mapId = e.id; def.displayName = e.name; def.description = e.description; def.prefab = prefab;
                def.routeSteps = routes[0]; def.accent = e.accent;
                EditorUtility.SetDirty(def);
                maps.Add(def);
            }
            content.maps = maps;
            EditorUtility.SetDirty(content);
            AssetDatabase.SaveAssets();
            Debug.Log("Mapas registrados: " + string.Join(", ", maps.Select(m => m.displayName + " (" + m.routeSteps + " casillas)").ToArray()));
        }

        public static List<int> RouteLengths(string prefabPath)
        {
            var root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                var board = root.GetComponentInChildren<MapBoard>();
                if (board == null) return new List<int>();
                var graph = board.BuildGraph();
                var problems = graph.Validate();
                if (problems.Count > 0) { Debug.LogError(prefabPath + ": " + string.Join("; ", problems.ToArray())); return new List<int>(); }
                return graph.RouteLengths();
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
    }
}
