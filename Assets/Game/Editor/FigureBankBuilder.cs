using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using RobaColores.Game.Core;
using RobaColores.Game.Presentation;

namespace RobaColores.Game.EditorTools
{
    // Importa el banco de figuras (FigureBank.txt) como FigureAsset y las agrega a GameContent.figures.
    // Es idempotente: volver a ejecutarlo actualiza las figuras existentes y no duplica nada.
    public static class FigureBankBuilder
    {
        const string BankPath = "Assets/Game/Editor/FigureBank.txt";
        const string Root = "Assets/Game/Data";

        [MenuItem("Roba Colores/Generar banco de figuras")]
        public static void Run()
        {
            var content = AssetDatabase.LoadAssetAtPath<GameContent>(Root + "/GameContent.asset");
            if (content == null) { Debug.LogError("Falta GameContent.asset: genera primero el contenido del juego."); return; }
            int added = Import(content);
            EditorUtility.SetDirty(content);
            AssetDatabase.SaveAssets();
            Debug.Log("Banco de figuras: " + added + " figuras nuevas; catalogo total " + content.figures.Count + ".");
        }

        // Devuelve cuantas figuras nuevas se agregaron. Lanza si una figura esta mal escrita (ancho distinto, letra desconocida...).
        public static int Import(GameContent content)
        {
            if (!AssetDatabase.IsValidFolder(Root + "/Figuras")) AssetDatabase.CreateFolder(Root, "Figuras");
            int added = 0;
            foreach (var block in Parse(File.ReadAllText(BankPath)))
            {
                string path = Root + "/Figuras/" + block.id + ".asset";
                var asset = AssetDatabase.LoadAssetAtPath<FigureAsset>(path);
                if (asset == null) { asset = ScriptableObject.CreateInstance<FigureAsset>(); AssetDatabase.CreateAsset(asset, path); }
                asset.figureId = block.id; asset.displayName = block.name; asset.category = block.category; asset.difficulty = block.difficulty; asset.rows = block.rows;
                EditorUtility.SetDirty(asset);
                asset.ToDefinition(content.palette).Validate(content.palette.Count);   // falla aqui si una fila esta mal escrita
                if (!content.figures.Contains(asset)) { content.figures.Add(asset); added++; }
            }
            return added;
        }

        struct Block { public string id, name, rows; public Category category; public Difficulty difficulty; }

        static List<Block> Parse(string text)
        {
            var list = new List<Block>();
            Block current = default(Block);
            var rows = new StringBuilder();
            bool open = false;
            Action close = () =>
            {
                if (!open) return;
                current.rows = rows.ToString().TrimEnd('\n');
                list.Add(current);
                rows.Length = 0;
                open = false;
            };
            foreach (var raw in text.Replace("\r", "").Split('\n'))
            {
                var line = raw.Trim();
                if (line.StartsWith("#")) continue;
                if (line.StartsWith("@"))
                {
                    close();
                    var parts = line.Substring(1).Split('|');
                    if (parts.Length != 4) throw new InvalidOperationException("Cabecera invalida en el banco de figuras: " + line);
                    current = new Block
                    {
                        id = parts[0].Trim(), name = parts[1].Trim(),
                        category = (Category)Enum.Parse(typeof(Category), parts[2].Trim()),
                        difficulty = (Difficulty)Enum.Parse(typeof(Difficulty), parts[3].Trim()),
                    };
                    open = true;
                    continue;
                }
                if (line.Length == 0) continue;
                if (open) rows.Append(line).Append('\n');
            }
            close();
            return list;
        }
    }
}
