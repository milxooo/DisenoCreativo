using UnityEngine;

namespace RobaColores.Game.Presentation
{
    // Un mapa jugable que el dueno de la sala puede elegir. El prefab trae el tablero (MapBoard), la camara y la luz.
    [CreateAssetMenu(menuName = "Roba Colores/Mapa", fileName = "Mapa")]
    public class MapDefinition : ScriptableObject
    {
        public string mapId;
        public string displayName;
        [TextArea(2, 4)] public string description;
        public GameObject prefab;
        [Tooltip("Casillas que mide cada ruta INICIO -> META (todas las rutas de todos los mapas deben medir lo mismo).")]
        public int routeSteps;
        public Color accent = new Color32(0xF2, 0xC2, 0x30, 255);
    }
}
