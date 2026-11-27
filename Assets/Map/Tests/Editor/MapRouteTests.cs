using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using RobaColores.Game.Core;
using RobaColores.Map.Editor;

namespace RobaColores.Map.Tests
{
    // Verificacion automatica del requisito: TODAS las rutas de TODOS los mapas miden lo mismo.
    //  - En casillas (pasos): exacta, 32 en cada ruta de cada mapa (es lo que mueve el dado).
    //  - En distancia (unidades del mapa): igual dentro de cada mapa (tolerancia 0.5 %) y entre mapas (tolerancia 2 %).
    public class MapRouteTests
    {
        static IEnumerable<string> MapPrefabs()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Map/Prefabs" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetDirectoryName(path).Replace((char)92, '/') == "Assets/Map/Prefabs" && Path.GetFileName(path).StartsWith("Mapa")) yield return path;
            }
        }

        [Test]
        public void ThereAreAtLeastThreeMaps()
        {
            Assert.GreaterOrEqual(MapPrefabs().Count(), 3, "Se esperaban al menos 3 mapas (A, B y C) en Assets/Map/Prefabs.");
        }

        [Test]
        public void EveryRouteOfEveryMapPrefabMeasuresTheSameNumberOfTiles()
        {
            foreach (var path in MapPrefabs())
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var board = prefab.GetComponentInChildren<MapBoard>();
                Assert.IsNotNull(board, path + " no tiene MapBoard.");
                var problems = RouteVerifier.Verify(board.BuildGraph(), RouteVerifier.RequiredSteps);
                Assert.IsEmpty(problems, path + ": " + string.Join(" ", problems.ToArray()));
            }
        }

        [Test]
        public void TheVerifierDetectsRoutesOfDifferentLength()
        {
            var b = new BoardGraph();
            b.Add(new BoardTile { Id = 0, Name = "S", IsStart = true });
            b.Add(new BoardTile { Id = 1, Name = "a" });
            b.Add(new BoardTile { Id = 2, Name = "b" });
            b.Add(new BoardTile { Id = 3, Name = "M", IsFinish = true });
            b.Connect(0, 1); b.Connect(1, 3); b.Connect(0, 2); b.Connect(2, 3);   // dos rutas de 2 casillas
            Assert.IsEmpty(RouteVerifier.Verify(b, 2));
            Assert.IsNotEmpty(RouteVerifier.Verify(b, 3), "Debe fallar si el largo esperado es otro.");

            var longer = new BoardGraph();
            longer.Add(new BoardTile { Id = 0, Name = "S", IsStart = true });
            longer.Add(new BoardTile { Id = 1, Name = "a" });
            longer.Add(new BoardTile { Id = 2, Name = "M", IsFinish = true });
            longer.Connect(0, 1); longer.Connect(1, 2); longer.Connect(0, 2);       // una ruta de 2 y otra de 1
            Assert.IsNotEmpty(RouteVerifier.Verify(longer, 2));
        }

        [Test]
        public void LayoutRoutesHaveTheSameDistanceWithinAndAcrossMaps()
        {
            var layouts = new Dictionary<string, Layout>
            {
                { "A", MapALayoutBalanced.Build() }, { "B", MapVariantLayouts.Chain() }, { "C", MapVariantLayouts.Rombo() },
            };
            var averages = new List<float>();
            foreach (var kv in layouts)
            {
                var routes = MapARouteAnalyzer.Routes(kv.Value);
                Assert.IsNotEmpty(routes, "Mapa " + kv.Key);
                float min = routes.Min(r => r.length), max = routes.Max(r => r.length);
                Assert.LessOrEqual((max - min) / min, 0.005f, "Mapa " + kv.Key + ": distancias distintas entre rutas (" + min + " a " + max + ").");
                Assert.IsTrue(routes.All(r => r.steps == RouteVerifier.RequiredSteps), "Mapa " + kv.Key + ": todas las rutas deben medir " + RouteVerifier.RequiredSteps + " casillas.");
                averages.Add((min + max) * 0.5f);
            }
            Assert.LessOrEqual((averages.Max() - averages.Min()) / averages.Min(), 0.02f, "Los mapas difieren mas de 2 % en distancia.");
        }
    }
}
