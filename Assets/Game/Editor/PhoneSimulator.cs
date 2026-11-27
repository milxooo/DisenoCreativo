using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;
using RobaColores.Game.Net;

namespace RobaColores.Game.EditorTools
{
    // Telefonos simulados para probar el modo simultaneo sin telefonos reales: se conectan a la sala por WebSocket
    // (igual que la pagina del navegador) y, cuando llega una ronda, el telefono "ganador" pinta la figura completa
    // y los demas pintan solo unas pocas celdas. La figura se la da el editor (el telefono real nunca la ve).
    public static class PhoneSimulator
    {
        sealed class Phone
        {
            public ClientWebSocket Socket = new ClientWebSocket();
            public int Seat;
            public string Token = "";
            public readonly ConcurrentQueue<string> Log = new ConcurrentQueue<string>();
            public bool Connected;
        }

        static readonly List<Phone> phones = new List<Phone>();
        static CancellationTokenSource cancel;

        // Seat del telefono que completara la figura (0 = ninguno la completa). Figura: indices de paleta por celda, -1 = vacia.
        public static int WinnerSeat;
        public static Func<int[]> TargetCells;
        public static int RoundDelayMs = 1500;

        [MenuItem("Roba Colores/Simular telefonos/Detener")]
        public static void Stop()
        {
            if (cancel != null) cancel.Cancel();
            foreach (var p in phones) { try { p.Socket.Abort(); p.Socket.Dispose(); } catch (Exception) { } }
            phones.Clear();
        }

        public static void Start(int port, int count)
        {
            Stop();
            cancel = new CancellationTokenSource();
            for (int i = 0; i < count; i++)
            {
                var phone = new Phone();
                phones.Add(phone);
                Task.Run(() => Run(phone, port, cancel.Token));
            }
        }

        // Cierra el WebSocket del telefono (como apagar la pantalla o salir de la zona de Wi-Fi) sin borrar su token.
        public static void Drop(int index)
        {
            try { phones[index].Socket.Abort(); } catch (Exception) { }
        }

        public static void Reconnect(int index, int port)
        {
            var old = phones[index];
            var fresh = new Phone { Token = old.Token, Seat = old.Seat };
            phones[index] = fresh;
            Task.Run(() => Run(fresh, port, cancel.Token));
        }

        public static string Report()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < phones.Count; i++)
            {
                var p = phones[i];
                var lines = new List<string>(p.Log);
                sb.AppendLine("Telefono " + (i + 1) + " asiento=" + p.Seat + " conectado=" + p.Connected + " mensajes=" + lines.Count);
                for (int k = Math.Max(0, lines.Count - 4); k < lines.Count; k++) sb.AppendLine("   " + (lines[k].Length > 110 ? lines[k].Substring(0, 110) : lines[k]));
            }
            return sb.ToString();
        }

        static async Task Run(Phone p, int port, CancellationToken ct)
        {
            try
            {
                await p.Socket.ConnectAsync(new Uri("ws://127.0.0.1:" + port + "/ws"), ct).ConfigureAwait(false);
                p.Connected = true;
                await Send(p, "{\"t\":\"join\",\"token\":\"" + p.Token + "\"}", ct).ConfigureAwait(false);
                var buffer = new byte[32768];
                var rng = new System.Random(p.GetHashCode());
                while (p.Socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
                {
                    var sb = new StringBuilder();
                    WebSocketReceiveResult r;
                    do
                    {
                        r = await p.Socket.ReceiveAsync(new ArraySegment<byte>(buffer), ct).ConfigureAwait(false);
                        if (r.MessageType == WebSocketMessageType.Close) { p.Connected = false; return; }
                        sb.Append(Encoding.UTF8.GetString(buffer, 0, r.Count));
                    } while (!r.EndOfMessage);

                    string text = sb.ToString();
                    p.Log.Enqueue(text);
                    var msg = MiniJson.TryParseObject(text);
                    if (msg == null) continue;
                    string type = MiniJson.GetString(msg, "t");
                    if (type == "lobby" || type == "started")
                    {
                        p.Seat = MiniJson.GetInt(msg, "seat", p.Seat);
                        string t = MiniJson.GetString(msg, "token");
                        if (!string.IsNullOrEmpty(t)) p.Token = t;
                    }
                    else if (type == "round") PlayRound(p, msg, rng, ct);
                }
            }
            catch (Exception) { }
            p.Connected = false;
        }

        static void PlayRound(Phone p, Dictionary<string, object> msg, System.Random rng, CancellationToken ct)
        {
            int w = MiniJson.GetInt(msg, "w", 0);
            var target = TargetCells != null ? TargetCells() : null;
            if (target == null || target.Length != w * MiniJson.GetInt(msg, "h", 0)) return;
            bool winner = p.Seat == WinnerSeat;
            Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(RoundDelayMs + p.Seat * 150, ct).ConfigureAwait(false);
                    var order = new List<int>();
                    for (int i = 0; i < target.Length; i++) if (target[i] >= 0) order.Add(i);
                    int count = winner ? order.Count : Math.Max(1, order.Count / 4);
                    for (int k = 0; k < count && p.Socket.State == WebSocketState.Open; k++)
                    {
                        int i = order[k];
                        await Send(p, "{\"t\":\"paint\",\"x\":" + (i % w) + ",\"y\":" + (i / w) + ",\"c\":" + target[i] + "}", ct).ConfigureAwait(false);
                        await Task.Delay(40, ct).ConfigureAwait(false);
                    }
                }
                catch (Exception) { }
            }, ct);
        }

        static Task Send(Phone p, string text, CancellationToken ct)
        {
            return p.Socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(text)), WebSocketMessageType.Text, true, ct);
        }
    }
}
