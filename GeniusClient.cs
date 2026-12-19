using System.IO;
using System.Net.Sockets;
using System.Text;

namespace GeniusControl;

public class GeniusClient : IDisposable
{
    private TcpClient? _client;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private CancellationTokenSource? _cts;
    private int _seq = 1;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public string Name { get; }
    public int DefaultPort { get; }
    public bool IsConnected => _client?.Connected ?? false;

    public event Action<bool>? ConnectionChanged;
    public event Action<string>? VersionReceived;
    public event Action<Dictionary<string, string>>? StatusReceived;
    public event Action<string>? RawLineReceived;

    public GeniusClient(string name, int defaultPort)
    {
        Name = name;
        DefaultPort = defaultPort;
    }

    public async Task ConnectAsync(string host, int? port = null)
    {
        Disconnect();
        _cts = new CancellationTokenSource();
        _client = new TcpClient { NoDelay = true };

        await _client.ConnectAsync(host, port ?? DefaultPort, _cts.Token);

        var stream = _client.GetStream();
        _reader = new StreamReader(stream, Encoding.ASCII);
        // 4O3A / Flex Genius API requires bare LF (\n) line endings
        _writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\n" };

        ConnectionChanged?.Invoke(true);
        _ = Task.Run(() => ReadLoopAsync(_cts.Token));
    }

    public void Disconnect()
    {
        _cts?.Cancel();
        try { _writer?.Dispose(); } catch { }
        try { _reader?.Dispose(); } catch { }
        try { _client?.Close(); } catch { }
        _client = null;
        ConnectionChanged?.Invoke(false);
    }

    public async Task<int> SendCommandAsync(string command)
    {
        if (!IsConnected || _writer == null) return -1;

        await _sendLock.WaitAsync();
        try
        {
            int seq = _seq++;
            if (_seq > 255) _seq = 1;

            string wire = $"C{seq}|{command}";
            await _writer.WriteLineAsync(wire);
            RawLineReceived?.Invoke($">> {wire}");
            return seq;
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task ReadLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _reader != null)
            {
                string? line = await _reader.ReadLineAsync(ct);
                if (line == null) break;

                line = line.Trim();
                if (string.IsNullOrEmpty(line)) continue;

                RawLineReceived?.Invoke($"<< {line}");

                if (line.StartsWith("V"))
                {
                    VersionReceived?.Invoke(line.Substring(1));
                }
                else if (line.StartsWith("S"))
                {
                    // Matches S0|..., S1|status ..., S3|status ..., etc.
                    int pipe = line.IndexOf('|');
                    if (pipe > 0 && pipe < line.Length - 1)
                    {
                        string payload = line[(pipe + 1)..];
                        if (payload.StartsWith("status ", StringComparison.OrdinalIgnoreCase))
                            payload = payload[7..];
                        else if (payload.StartsWith("state ", StringComparison.OrdinalIgnoreCase))
                            payload = payload[6..];

                        var dict = ParseKeyValues(payload);
                        if (dict.Count > 0) StatusReceived?.Invoke(dict);
                    }
                }
                else if (line.StartsWith("R"))
                {
                    var parts = line.Split('|', 3);
                    if (parts.Length == 3 && !string.IsNullOrWhiteSpace(parts[2]))
                    {
                        var dict = ParseKeyValues(parts[2]);
                        if (dict.Count > 0) StatusReceived?.Invoke(dict);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            RawLineReceived?.Invoke($"!! {Name} Error: {ex.Message}");
        }
        finally
        {
            ConnectionChanged?.Invoke(false);
        }
    }

    private static Dictionary<string, string> ParseKeyValues(string payload)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var tokens = payload.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        foreach (var token in tokens)
        {
            int eq = token.IndexOf('=');
            if (eq > 0 && eq < token.Length - 1)
            {
                result[token[..eq]] = token[(eq + 1)..];
            }
        }
        return result;
    }

    public void Dispose() => Disconnect();
}
