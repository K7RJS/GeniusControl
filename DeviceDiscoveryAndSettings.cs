using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace GeniusControl;

public class RelayPreset
{
    public int C1 { get; set; }
    public int L { get; set; }
    public int C2 { get; set; }
}

public class AppSettings
{
    public string FlexIp { get; set; } = "192.168.1.100";
    public string PgxlIp { get; set; } = "192.168.1.101";
    public string TgxlIp { get; set; } = "192.168.1.102";
    public bool AutoConnectOnStartup { get; set; } = true;
    public bool IsLogVisible { get; set; } = true;
    public bool IsMiniView { get; set; } = false;
    public bool AlwaysOnTop { get; set; } = false;

    // Auto-Standby idle timeout in minutes (0 = Disabled, 15, 30, 60)
    public int AutoStandbyMinutes { get; set; } = 30;

    // Automatic FLEX-6600 RF Drive Limiter when PGXL is in OPERATE
    public bool AutoLimitDrive { get; set; } = true;
    public int MaxAmpDriveWatts { get; set; } = 50;

    public string Ant1NameA { get; set; } = "ANT 1";
    public string Ant2NameA { get; set; } = "ANT 2";
    public string Ant1NameB { get; set; } = "ANT 1";
    public string Ant2NameB { get; set; } = "ANT 2";

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }

    public Dictionary<string, string> BandAntRulesA { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> BandAntRulesB { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, RelayPreset> RelayPresetsA { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, RelayPreset> RelayPresetsB { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public static class SettingsManager
{
    private static readonly string FolderPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GeniusControl");

    private static readonly string FilePath = Path.Combine(FolderPath, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                string json = File.ReadAllText(FilePath);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch { }
        return new AppSettings();
    }

    public static void Save(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(FolderPath);
            string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json);
        }
        catch { }
    }
}

public static class GeniusLanScanner
{
    public static async Task<(string? flexIp, string? pgxlIp, string? tgxlIp)> DiscoverAsync(Action<string>? log = null, int timeoutMs = 1500)
    {
        string? foundFlex = null;
        string? foundPgxl = null;
        string? foundTgxl = null;
        using var cts = new CancellationTokenSource(timeoutMs);

        int[] udpPorts = [4992, 9008, 9009, 9010, 9011];
        var udpTasks = udpPorts.Select(port => Task.Run(async () =>
        {
            try
            {
                using var udp = new UdpClient();
                udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udp.Client.Bind(new IPEndPoint(IPAddress.Any, port));

                while (!cts.IsCancellationRequested)
                {
                    var res = await udp.ReceiveAsync(cts.Token);
                    string payload = Encoding.ASCII.GetString(res.Buffer);
                    string senderIp = res.RemoteEndPoint.Address.ToString();

                    if (port == 4992 && (payload.Contains("FLEX", StringComparison.OrdinalIgnoreCase) || payload.Contains("model=", StringComparison.OrdinalIgnoreCase)))
                    {
                        foundFlex ??= senderIp;
                        log?.Invoke($"[UDP:{port}] Found FLEX Radio at {senderIp}");
                    }
                    else if (payload.Contains("PGXL", StringComparison.OrdinalIgnoreCase) ||
                             payload.Contains("Power Genius", StringComparison.OrdinalIgnoreCase))
                    {
                        foundPgxl ??= senderIp;
                        log?.Invoke($"[UDP:{port}] Found PGXL at {senderIp}");
                    }
                    else if (payload.Contains("TGXL", StringComparison.OrdinalIgnoreCase) ||
                             payload.Contains("Tuner Genius", StringComparison.OrdinalIgnoreCase))
                    {
                        foundTgxl ??= senderIp;
                        log?.Invoke($"[UDP:{port}] Found TGXL at {senderIp}");
                    }
                }
            }
            catch { }
        }, cts.Token)).ToList();

        var prefixes = GetLocalIpv4Prefixes();
        var probeTasks = new List<Task>();

        foreach (var prefix in prefixes)
        {
            for (int host = 1; host <= 254; host++)
            {
                string ip = $"{prefix}.{host}";
                probeTasks.Add(Task.Run(async () =>
                {
                    if (foundFlex == null && await CanConnectTcpAsync(ip, 4992, 350))
                    {
                        foundFlex ??= ip;
                        log?.Invoke($"[LAN Scan] Found FLEX Radio on TCP 4992 at {ip}");
                    }
                    if (foundPgxl == null && await CanConnectTcpAsync(ip, 9008, 350))
                    {
                        foundPgxl ??= ip;
                        log?.Invoke($"[LAN Scan] Found PGXL on TCP 9008 at {ip}");
                    }
                    if (foundTgxl == null && await CanConnectTcpAsync(ip, 9010, 350))
                    {
                        foundTgxl ??= ip;
                        log?.Invoke($"[LAN Scan] Found TGXL on TCP 9010 at {ip}");
                    }
                }));
            }
        }

        await Task.WhenAll(probeTasks);
        return (foundFlex, foundPgxl, foundTgxl);
    }

    private static async Task<bool> CanConnectTcpAsync(string ip, int port, int timeoutMs)
    {
        try
        {
            using var tcp = new TcpClient();
            using var cts = new CancellationTokenSource(timeoutMs);
            await tcp.ConnectAsync(ip, port, cts.Token);
            return tcp.Connected;
        }
        catch
        {
            return false;
        }
    }

    private static List<string> GetLocalIpv4Prefixes()
    {
        var list = new List<string>();
        foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (nic.OperationalStatus != OperationalStatus.Up) continue;
            if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

            foreach (var addr in nic.GetIPProperties().UnicastAddresses)
            {
                if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                var bytes = addr.Address.GetAddressBytes();
                if (bytes[0] == 169 && bytes[1] == 254) continue;

                string prefix = $"{bytes[0]}.{bytes[1]}.{bytes[2]}";
                if (!list.Contains(prefix)) list.Add(prefix);
            }
        }
        return list;
    }
}
