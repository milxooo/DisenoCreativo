using System;
using System.Collections.Generic;
using RobaColores.Game.Core;

namespace RobaColores.Game.Presentation
{
    [Serializable]
    public struct PlayerSetup
    {
        public int number;          // 1..N
        public int characterIndex;  // posicion en GameContent.characters
        public string name;
    }

    // Seleccion confirmada en el menu que la escena de partida lee. En el modo simultaneo los jugadores
    // llegan por el QR y esta lista se construye en orden de llegada (guion izquierdo -> derecho).
    public static class SessionSetup
    {
        static List<PlayerSetup> players = new List<PlayerSetup>();

        public static IList<PlayerSetup> Players { get { return players; } }
        public static bool HasSelection { get { return players.Count > 0; } }
        public static GameMode Mode { get; set; } = GameMode.TurnBased;
        public static string MapId { get; set; } = "MapaA";

        // Guarda la seleccion. Falla si no es valida: asi la partida nunca recibe datos incompletos.
        public static void Commit(CharacterSelection selection)
        {
            Commit(selection, GameMode.TurnBased, "MapaA");
        }

        public static void Commit(CharacterSelection selection, GameMode mode, string mapId)
        {
            var characters = selection.ConfirmedCharacters();   // lanza si falta alguien o hay repetidos no permitidos
            var list = new List<PlayerSetup>();
            for (int i = 0; i < characters.Length; i++)
                list.Add(new PlayerSetup { number = i + 1, characterIndex = characters[i], name = "Jugador " + (i + 1) });
            Commit(list, mode, mapId);
        }

        // Los nombres y personajes vienen del movil en el modo simultaneo; el orden de la lista es el de llegada.
        public static void Commit(IList<PlayerSetup> confirmed, GameMode mode, string mapId)
        {
            if (confirmed == null || confirmed.Count < 2)
                throw new InvalidOperationException("Se necesitan al menos dos jugadores.");
            int max = mode == GameMode.Simultaneous ? 4 : 6;
            if (confirmed.Count > max)
                throw new InvalidOperationException("Este modo admite como maximo " + max + " jugadores.");
            var list = new List<PlayerSetup>();
            for (int i = 0; i < confirmed.Count; i++)
            {
                var p = confirmed[i];
                list.Add(new PlayerSetup
                {
                    number = i + 1,
                    characterIndex = Math.Max(0, p.characterIndex),
                    name = string.IsNullOrEmpty(p.name) ? "Jugador " + (i + 1) : p.name
                });
            }
            players = list;
            Mode = mode;
            MapId = string.IsNullOrEmpty(mapId) ? "MapaA" : mapId;
        }

        public static void Clear()
        {
            players = new List<PlayerSetup>();
            Mode = GameMode.TurnBased;
            MapId = "MapaA";
        }
    }
}
