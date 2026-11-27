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

    // Seleccion confirmada en el menu que la escena de partida lee: modo, mapa y jugadores.
    public static class SessionSetup
    {
        static List<PlayerSetup> players = new List<PlayerSetup>();

        public static IList<PlayerSetup> Players { get { return players; } }
        public static bool HasSelection { get { return players.Count > 0; } }

        // Modo y mapa que elige el dueno de la sala antes de iniciar. Por defecto: el modo por turnos y el primer mapa.
        public static GameMode Mode = GameMode.Turnos;
        public static int MapIndex;

        // Guarda la seleccion. Falla si no es valida: asi la partida nunca recibe datos incompletos.
        public static void Commit(CharacterSelection selection)
        {
            var characters = selection.ConfirmedCharacters();   // lanza si falta alguien o hay repetidos no permitidos
            var list = new List<PlayerSetup>();
            for (int i = 0; i < characters.Length; i++)
                list.Add(new PlayerSetup { number = i + 1, characterIndex = characters[i], name = "Jugador " + (i + 1) });
            players = list;
        }

        // Modo simultaneo: los jugadores se ubican por orden de llegada (1, 2, 3, 4) y reciben el personaje de su numero.
        public static void CommitSeats(int seatCount, int characterCount)
        {
            if (seatCount < 1 || characterCount < seatCount) throw new InvalidOperationException("No hay suficientes personajes para " + seatCount + " jugadores.");
            var list = new List<PlayerSetup>();
            for (int i = 0; i < seatCount; i++)
                list.Add(new PlayerSetup { number = i + 1, characterIndex = i, name = "Jugador " + (i + 1) });
            players = list;
        }

        public static void Clear() { players = new List<PlayerSetup>(); }
    }
}
