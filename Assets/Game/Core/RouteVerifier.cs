using System.Collections.Generic;
using System.Linq;

namespace RobaColores.Game.Core
{
    // Comprueba que un tablero es jugable y que TODAS sus rutas INICIO -> META miden lo mismo.
    // La longitud se mide en CASILLAS (pasos): es lo que usa el juego, porque el dado mueve N casillas.
    // La distancia en unidades del mapa se verifica aparte (en el editor), con una tolerancia.
    public static class RouteVerifier
    {
        // Casillas que mide cada ruta en TODOS los mapas (los tres miden lo mismo para que ningun mapa favorezca a nadie).
        public const int RequiredSteps = 32;

        public static List<string> Verify(BoardGraph graph, int expectedSteps)
        {
            var problems = graph.Validate();
            if (problems.Count > 0) return problems;
            var lengths = graph.RouteLengths();
            if (lengths.Count == 0) { problems.Add("No hay ninguna ruta de INICIO a META."); return problems; }
            var distinct = lengths.Distinct().OrderBy(n => n).ToList();
            if (distinct.Count > 1)
                problems.Add("Las rutas no miden lo mismo: " + string.Join(", ", distinct.Select(n => n.ToString()).ToArray()) + " casillas (" + lengths.Count + " rutas).");
            if (distinct.Count == 1 && distinct[0] != expectedSteps)
                problems.Add("Todas las rutas miden " + distinct[0] + " casillas y deberian medir " + expectedSteps + ".");
            return problems;
        }

        public static List<string> Verify(BoardGraph graph) { return Verify(graph, RequiredSteps); }
    }
}
