using System;
using System.Text;
using UnityEditor;
using UnityEngine;
using RobaColores.Game.Core;
using RobaColores.Game.Presentation;

namespace RobaColores.Game.EditorTools
{
    // Comprueba el catalogo real: figuras validas y, por cada categoria y dificultad, al menos MinPerCell figuras
    // (con menos, una categoria podria repetir la misma figura dos veces seguidas).
    public static class FigureBankCheck
    {
        public const int MinPerCell = 3;

        [MenuItem("Roba Colores/Verificar banco de figuras")]
        public static void Run()
        {
            string report = Report(out bool ok);
            if (ok) Debug.Log(report); else Debug.LogError(report);
        }

        public static string Report(out bool ok)
        {
            ok = true;
            var content = AssetDatabase.LoadAssetAtPath<GameContent>("Assets/Game/Data/GameContent.asset");
            var catalog = content.BuildCatalog();
            var sb = new StringBuilder();
            foreach (var f in catalog.All)
            {
                try { f.Validate(content.palette.Count); }
                catch (Exception e) { ok = false; sb.AppendLine("FIGURA INVALIDA: " + e.Message); }
            }
            int max = 0;
            foreach (var f in catalog.All) max = Math.Max(max, f.ColoredPixels);
            foreach (Category c in Enum.GetValues(typeof(Category)))
            {
                sb.Append(c + ": ");
                foreach (Difficulty d in Enum.GetValues(typeof(Difficulty)))
                {
                    int n = catalog.Find(c, d).Count;
                    if (n < MinPerCell) ok = false;
                    sb.Append(d + "=" + n + " ");
                }
                sb.AppendLine();
            }
            sb.AppendLine("Total: " + catalog.All.Count + " figuras; la mas grande tiene " + max + " pixeles. " + (ok ? "CORRECTO" : "HAY PROBLEMAS (minimo " + MinPerCell + " por celda)"));
            return sb.ToString();
        }
    }
}
