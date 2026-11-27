using System;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace RobaColores.Game.Net
{
    // Busca la direccion IPv4 de la red local (la del Wi-Fi o el cable) que los telefonos pueden alcanzar.
    // Descarta adaptadores virtuales (VPN, Hyper-V, WSL, VirtualBox...) y prefiere los que tienen puerta de enlace.
    public static class LocalAddress
    {
        static readonly string[] VirtualMarks = { "virtual", "vmware", "vbox", "hyper-v", "vethernet", "docker", "wsl", "tap-", "vpn", "pseudo", "bluetooth", "loopback", "tailscale", "zerotier" };

        public static IPAddress Best()
        {
            IPAddress best = null;
            int bestScore = int.MinValue;
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    string label = (nic.Name + " " + nic.Description).ToLowerInvariant();
                    bool virtualAdapter = false;
                    foreach (var mark in VirtualMarks) if (label.Contains(mark)) virtualAdapter = true;

                    var props = nic.GetIPProperties();
                    bool hasGateway = false;
                    foreach (var g in props.GatewayAddresses)
                        if (g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)) hasGateway = true;

                    foreach (var u in props.UnicastAddresses)
                    {
                        var ip = u.Address;
                        if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip)) continue;
                        var b = ip.GetAddressBytes();
                        if (b[0] == 169 && b[1] == 254) continue;   // sin DHCP
                        int score = 0;
                        if (hasGateway) score += 20;
                        if (virtualAdapter) score -= 30;
                        if (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) score += 6;
                        else if (nic.NetworkInterfaceType == NetworkInterfaceType.Ethernet) score += 4;
                        if (b[0] == 192 && b[1] == 168) score += 5;
                        else if (b[0] == 10) score += 3;
                        else if (b[0] == 172 && b[1] >= 16 && b[1] <= 31) score += 3;
                        if (score > bestScore) { bestScore = score; best = ip; }
                    }
                }
            }
            catch (Exception) { /* sin informacion de red */ }
            return best;
        }
    }
}
