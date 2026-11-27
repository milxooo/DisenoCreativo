using System;
using System.IO;
using UnityEngine;
using RobaColores.Game.Net;

namespace RobaColores.Game.Presentation
{
    // La sala del modo simultaneo en la pantalla del anfitrion: abre el servidor local, sirve la pagina del telefono
    // y sobrevive al cambio de escena (Menu -> Partida). Solo UN consumidor atiende la sala a la vez
    // (el vestibulo del menu o la partida): llama a Pump cada fotograma y recibe los eventos.
    public sealed class RoomHost : MonoBehaviour
    {
        public const int PreferredPort = 8765;

        static RoomHost instance;

        public static RoomHost Instance { get { return instance; } }

        public Room Room { get; private set; }
        public LocalWebServer Server { get; private set; }
        public string JoinUrl { get; private set; }
        public bool Running { get { return Server != null && Server.IsRunning; } }
        public string Error { get; private set; }

        // Abre (o reutiliza) la sala. Si no se puede abrir el servidor, Running es false y Error explica por que.
        public static RoomHost Open()
        {
            if (instance != null && instance.Running) return instance;
            if (instance != null) Shutdown();
            var go = new GameObject("RoomHost");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<RoomHost>();
            instance.StartServer();
            return instance;
        }

        public static void Shutdown()
        {
            if (instance == null) return;
            Destroy(instance.gameObject);
            instance.Stop();   // cierra ya: Destroy solo se aplica al final del fotograma
            instance = null;
        }

        void StartServer()
        {
            // La ruta se lee aqui (hilo principal): los hilos de red no pueden pedirsela a Unity.
            string pagePath = Path.Combine(Application.streamingAssetsPath, "phone", "index.html");
            Room = new Room();
            Server = new LocalWebServer(() =>
            {
                try { return File.ReadAllText(pagePath); }
                catch (Exception e) { return "<h1>No se encontro la pagina del telefono</h1><p>" + e.Message + "</p>"; }
            });
            Room.Attach(Server);
            if (!Server.Start(PreferredPort, 30))
            {
                Error = "No se pudo abrir un puerto de red. Revisa el cortafuegos o cierra otras copias del juego.";
                Debug.LogError(Error);
                return;
            }
            var ip = LocalAddress.Best();
            if (ip == null) Error = "No se encontro una red Wi-Fi o cable. Conecta el equipo a la misma red que los telefonos.";
            JoinUrl = "http://" + (ip != null ? ip.ToString() : "127.0.0.1") + ":" + Server.Port + "/";
            Debug.Log("Sala abierta en " + JoinUrl);
        }

        // Atiende la sala: devuelve los eventos de este fotograma (entradas, salidas, pixeles pintados...).
        public System.Collections.Generic.List<RoomEvent> Pump(float dt)
        {
            return Room != null ? Room.Update(dt) : new System.Collections.Generic.List<RoomEvent>();
        }

        void Stop()
        {
            if (Room != null) Room.Close();
            if (Server != null) Server.Dispose();
            Room = null; Server = null;
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
            Stop();
        }

        void OnApplicationQuit() { Stop(); }
    }
}
