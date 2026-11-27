using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using RobaColores.Game.Core;
using RobaColores.Game.Presentation;
using RobaColores.Map.Editor;
using static RobaColores.Map.Editor.MapAtlasGenerator;

namespace RobaColores.Game.EditorTools
{
    // Genera los datos jugables: paleta de dibujo, ajustes, 126 figuras del catalogo, personajes provisionales y GameContent.
    // Es idempotente: volver a ejecutarlo actualiza los assets existentes.
    public static class GameContentBuilder
    {
        const string Root = "Assets/Game/Data";

        struct Pawn { public string name, displayName; public Color color; public int cell; }

        [MenuItem("Roba Colores/Fase 2 - Generar contenido del juego")]
        public static void Run()
        {
            EnsureFolder("Assets/Game", "Data"); EnsureFolder(Root, "Figuras"); EnsureFolder(Root, "Personajes");
            EnsureFolder("Assets/Game", "Prefabs"); EnsureFolder("Assets/Game", "Meshes");

            var palette = Load<PaletteAsset>(Root + "/Palette.asset");
            palette.entries = new List<PaletteAsset.Entry>
            {
                E("Rojo", 'R', "D8363A"), E("Naranja", 'O', "F08A24"), E("Amarillo", 'Y', "F2D335"), E("Verde", 'G', "3FAE4A"),
                E("Azul", 'B', "3C78D8"), E("Morado", 'P', "8E4FBF"), E("Negro", 'K', "2B2B33"), E("Blanco", 'W', "F4EFE0"),
            };
            EditorUtility.SetDirty(palette);

            var settings = Load<GameSettingsAsset>(Root + "/GameSettings.asset");
            settings.minPlayers = 2; settings.maxPlayers = 6; settings.allowRepeatedCharacters = false;
            settings.moveDieFaces = new List<MoveFaceData>
            {
                new MoveFaceData { kind = MoveFaceKind.Advance, steps = 1 }, new MoveFaceData { kind = MoveFaceKind.Advance, steps = 2 },
                new MoveFaceData { kind = MoveFaceKind.Advance, steps = 3 }, new MoveFaceData { kind = MoveFaceKind.Advance, steps = 4 },
                new MoveFaceData { kind = MoveFaceKind.LoseTurn }, new MoveFaceData { kind = MoveFaceKind.TimePenalty },
            };
            EditorUtility.SetDirty(settings);

            var content = Load<GameContent>(Root + "/GameContent.asset");
            content.settings = settings; content.palette = palette;
            content.uiFont = AssetDatabase.LoadAssetAtPath<Font>("Assets/Map/Fonts/PirataOne-Regular.ttf");
            content.markerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Map/Prefabs/Props/Marcador.prefab");

            content.figures = new List<FigureAsset>();
            foreach (var f in FigureLibrary.Figures)
            {
                var asset = Load<FigureAsset>(Root + "/Figuras/" + f.id + ".asset");
                asset.figureId = f.id; asset.displayName = f.name; asset.category = f.cat; asset.difficulty = f.diff; asset.rows = f.rows;
                EditorUtility.SetDirty(asset);
                asset.ToDefinition(palette).Validate(palette.Count);   // falla aqui si una fila esta mal escrita
                content.figures.Add(asset);
            }

            var pawns = new[]
            {
                new Pawn { name = "Pirata Rojo", displayName = "Grumete", color = Hex("D8363A"), cell = TileRed },
                new Pawn { name = "Pirata Azul", displayName = "Oso Marinero", color = Hex("3C78D8"), cell = TileBlue },
                new Pawn { name = "Pirata Verde", displayName = "Pulpo Bucanero", color = Hex("3FAE4A"), cell = TileGreen },
                new Pawn { name = "Pirata Morado", displayName = "Capitán Brújula", color = Hex("8E4FBF"), cell = TilePurple },
                new Pawn { name = "Pirata Naranja", displayName = "Pirata Pixel", color = Hex("F08A24"), cell = TileOrange },
                new Pawn { name = "Pirata Amarillo", displayName = "Arquera del Mar", color = Hex("F2D335"), cell = TileYellow },
            };
            content.characters = new List<CharacterAsset>();
            for (int i = 0; i < pawns.Length; i++)
            {
                var p = pawns[i];
                string key = p.name.Replace(" ", "_");
                var c = Load<CharacterAsset>(Root + "/Personajes/" + key + ".asset");
                c.id = key.ToLowerInvariant();
                c.displayName = p.displayName;
                c.description = "Personaje ilustrado con su retrato y modelo de tablero.";
                c.mainColor = p.color;
                c.pawnPrefab = BuildPawn(key, p.cell);
                c.portrait = PortraitPainter.Build(Root + "/Personajes/Retratos", key, p.color, i);
                EditorUtility.SetDirty(c);
                content.characters.Add(c);
            }
            content.menuArt = MenuArtBuilder.Run();

            EditorUtility.SetDirty(content);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        static GameObject BuildPawn(string name, int bodyCell)
        {
            var b = new VoxelMeshBuilder()
                .Add(-0.15f, 0, 0, 0.2f, 0.45f, 0.2f, Iron)
                .Add(0.15f, 0, 0, 0.2f, 0.45f, 0.2f, Iron)
                .Add(0, 0.45f, 0, 0.6f, 0.55f, 0.35f, bodyCell)
                .Add(0, 1.0f, 0, 0.45f, 0.4f, 0.4f, Bone)
                .Add(-0.1f, 1.15f, -0.2f, 0.08f, 0.08f, 0.04f, Outline)
                .Add(0.1f, 1.15f, -0.2f, 0.08f, 0.08f, 0.04f, Outline)
                .Add(0, 1.4f, 0, 0.62f, 0.14f, 0.52f, ClothBlack)
                .Add(0, 1.54f, 0, 0.4f, 0.2f, 0.34f, bodyCell);
            var mesh = b.ToMesh("Pawn_" + name);
            string meshPath = "Assets/Game/Meshes/Pawn_" + name + ".asset";
            AssetDatabase.DeleteAsset(meshPath);
            AssetDatabase.CreateAsset(mesh, meshPath);

            var go = new GameObject("Pawn_" + name);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>("Assets/Map/Materials/MapAtlas.mat");
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, "Assets/Game/Prefabs/Pawn_" + name + ".prefab");
            Object.DestroyImmediate(go);
            return prefab;
        }

        static PaletteAsset.Entry E(string name, char letter, string hex)
        {
            return new PaletteAsset.Entry { name = name, letter = letter, color = Hex(hex) };
        }

        static Color Hex(string hex) { ColorUtility.TryParseHtmlString("#" + hex, out var c); return c; }

        static T Load<T>(string path) where T : ScriptableObject
        {
            var a = AssetDatabase.LoadAssetAtPath<T>(path);
            if (a == null) { a = ScriptableObject.CreateInstance<T>(); AssetDatabase.CreateAsset(a, path); }
            return a;
        }

        static void EnsureFolder(string parent, string name)
        {
            if (!AssetDatabase.IsValidFolder(parent + "/" + name)) AssetDatabase.CreateFolder(parent, name);
        }
    }
}
