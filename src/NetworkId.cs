using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Hekate;

/// <summary>Bağlı ağı ağ geçidinden tanır; sağlayıcı değişince yöntem yeniden seçilebilsin.</summary>
public static class NetworkId
{
    [DllImport("iphlpapi.dll")] static extern int SendARP(uint dst, uint src, byte[] mac, ref int len);

    /// <returns>Bağlantı yoksa null.</returns>
    public static string? Current()
    {
        try
        {
            using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            s.Connect(new IPEndPoint(IPAddress.Parse("1.1.1.1"), 443)); // paket göndermez, yalnızca rotayı seçer
            var local = ((IPEndPoint)s.LocalEndPoint!).Address;
            var nic = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n =>
                n.GetIPProperties().UnicastAddresses.Any(a => a.Address.Equals(local)));
            if (nic is null) return null;
            var gw = nic.GetIPProperties().GatewayAddresses.Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
            string key = nic.Id;
            if (gw != null)
            {
                var mac = new byte[6]; int len = 6;
                if (SendARP(BitConverter.ToUInt32(gw.GetAddressBytes()), 0, mac, ref len) == 0) key = Convert.ToHexString(mac);
                key += "|" + gw;
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        }
        catch (Exception e) when (e is SocketException or NetworkInformationException) { return null; }
    }
}
