using System;
using System.Collections.Generic;

namespace RobaColores.Map
{
    // Datos de los mapas seleccionables. Sin dependencias de Unity: se puede usar desde uGUI
    // (o desde cualquier otro sistema) para construir el menu de seleccion.
    public sealed class MapDefinition
    {
        public string Id;
        public string Name;
        public string Subtitle;
        public string Description;
        public string PrefabPath;
        public string ScenePath;
        public string Accent;   // color hexadecimal, p. ej. #F08A24
        public float CameraSize; // zoom ortografico con el que debe verse en partida y en el preview

        public MapDefinition(string id, string name, string subtitle, string description,
                             string prefabPath, string scenePath, string accent, float cameraSize = 20f)
        {
            Id = id;
            Name = name;
            Subtitle = subtitle;
            Description = description;
            PrefabPath = prefabPath;
            ScenePath = scenePath;
            Accent = accent;
            CameraSize = cameraSize;
        }

        // Clave para Resources.Load<GameObject>(def.ResourcesKey).
        public string ResourcesKey { get { return "Maps/" + Id; } }

        public override string ToString() { return Id + " - " + Name; }
    }

    public static class MapCatalog
    {
        public const string MapaA = "MapaA";
        public const string MapaVolcan = "MapaVolcan";
        public const string MapaHielo = "MapaHielo";
        public const string MapaSelva = "MapaSelva";

        static readonly MapDefinition[] definitions =
        {
            new MapDefinition(
                MapaA, "Isla pirata", "El tablero original",
                "Un archipielago de arena, palmeras y tesoros. Seis caminos hacia la meta.",
                "Assets/Map/Prefabs/MapaA.prefab", "Assets/Map/Scenes/MapaA.unity", "#F2C230", 20f),
            new MapDefinition(
                MapaVolcan, "Volcan de lava", "Roca y fuego",
                "Un cráter de roca con lava ámbar, antorchas y dos caminos que serpentean en doble S.",
                "Assets/Map/Prefabs/MapaVolcan.prefab", "Assets/Map/Scenes/MapaVolcan.unity", "#F0623C", 28.5f),
            new MapDefinition(
                MapaHielo, "Fiordo helado", "Hielo y mar",
                "Un archipiélago simétrico de hielo con fiordos, icebergs escalonados y barcos varados.",
                "Assets/Map/Prefabs/MapaHielo.prefab", "Assets/Map/Scenes/MapaHielo.unity", "#8FD8F5", 26f),
            new MapDefinition(
                MapaSelva, "Selva verde", "Cuevas y tesoros",
                "Una isla irregular e inclinada con caminos en S, palmeras, cuevas y cofres.",
                "Assets/Map/Prefabs/MapaSelva.prefab", "Assets/Map/Scenes/MapaSelva.unity", "#5FC96A", 25f),
        };

        public static IReadOnlyList<MapDefinition> All { get { return definitions; } }

        // Copia nueva para que la UI pueda ordenarla o modificarla sin tocar el catalogo.
        public static string[] Ids
        {
            get
            {
                var result = new string[definitions.Length];
                for (int i = 0; i < definitions.Length; i++) result[i] = definitions[i].Id;
                return result;
            }
        }

        public static MapDefinition Get(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < definitions.Length; i++)
                if (string.Equals(definitions[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    return definitions[i];
            return null;
        }
    }
}
