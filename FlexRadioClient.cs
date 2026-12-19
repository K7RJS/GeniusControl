using System.IO;
using System.Net.Sockets;
using System.Text;

namespace GeniusControl;

public class FlexSliceInfo
{
    public string Letter { get; set; } = "";
    public string FreqMhz { get; set; } = "---";
    public string Mode { get; set; } = "---";
    public bool IsTx { get; set; }
    public bool InUse { get; set; }
}

public class FlexRadioClient : IDisposable
{
    private TcpClient? _client;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private CancellationTokenSource? _cts;
    private int _seq = 1;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private readonly Dictionary<int, FlexSliceInfo> _slices = new();

    public bool IsConnected => _client?.Connected ?? false;
    public int CurrentRfPower { get; private set; } = -1;
    public bool IsTransmitting { get; private set; }

    public event Action<bool>? ConnectionChanged;
    public event Action<IReadOnlyList<FlexSliceInfo>>? SlicesUpdated;
    public event Action<int>? RfPowerChanged;
    public event Action<bool>? TransmitStateChanged;
    public event Action<string>? RawLineReceived;

    public async Task ConnectAsync(string host, int port = 4992)
    {
        Disconnect();
        _cts = new CancellationTokenSource();
        _client = new TcpClient { NoDelay = true };

        await _client.ConnectAsync(host, port, _cts.Token);

        var stream = _client.GetStream();
        _reader = new StreamReader(stream, Encoding.ASCII);
        _writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\n" };

        ConnectionChanged?.Invoke(true);
        _ = Task.Run(() => ReadLoopAsync(_cts.Token));

        await Task.Delay(120);
        await SendCommandAsync("sub slice all");
        await SendCommandAsync("sub tx all");
    }

    public void Disconnect()
    {
        _cts?.Cancel();
        try { _writer?.Dispose(); } catch { }
        try { _reader?.Dispose(); } catch { }
        try { _client?.Close(); } catch { }
        _client = null;
        _slices.Clear();
        CurrentRfPower = -1;
        IsTransmitting = false;
        ConnectionChanged?.Invoke(false);
    }

    public async Task<int> SendCommandAsync(string command)
    {
        if (!IsConnected || _writer == null) return -1;

        await _sendLock.WaitAsync();
        try
        {
            int seq = _seq++;
            if (_seq > 999) _seq = 1;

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

    public async Task EnforceDriveLimitAsync(int maxWatts)
    {
        if (!IsConnected) return;
        int clamped = Math.Clamp(maxWatts, 1, 100);
        if (CurrentRfPower < 0 || CurrentRfPower > clamped)
        {
            await SendCommandAsync($"transmit set rfpower={clamped}");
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

                if (line.StartsWith("S"))
                {
                    ParseStatusLine(line);
                }
                else if (line.StartsWith("V") || line.StartsWith("H"))
                {
                    RawLineReceived?.Invoke($"<< {line}");
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            RawLineReceived?.Invoke($"!! FLEX Error: {ex.Message}");
        }
        finally
        {
            ConnectionChanged?.Invoke(false);
        }
    }

    private void ParseStatusLine(string line)
    {
        int pipe = line.IndexOf('|');
        if (pipe < 0 || pipe >= line.Length - 1) return;

        string body = line[(pipe + 1)..].Trim();

        if (body.StartsWith("slice ", StringComparison.OrdinalIgnoreCase))
        {
            var tokens = body.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length >= 3 && int.TryParse(tokens[1], out int sliceIdx))
            {
                if (!_slices.TryGetValue(sliceIdx, out var slice))
                {
                    slice = new FlexSliceInfo { Letter = ((char)('A' + sliceIdx)).ToString() };
                    _slices[sliceIdx] = slice;
                }

                for (int i = 2; i < tokens.Length; i++)
                {
                    int eq = tokens[i].IndexOf('=');
                    if (eq <= 0 || eq >= tokens[i].Length - 1) continue;

                    string k = tokens[i][..eq];
                    string v = tokens[i][(eq + 1)..];

                    if (k.Equals("in_use", StringComparison.OrdinalIgnoreCase))
                        slice.InUse = v == "1";
                    else if (k.Equals("RF_frequency", StringComparison.OrdinalIgnoreCase) && double.TryParse(v, out double mhz))
                        slice.FreqMhz = $"{mhz:F3} MHz";
                    else if (k.Equals("mode", StringComparison.OrdinalIgnoreCase))
                        slice.Mode = v.ToUpperInvariant();
                    else if (k.Equals("tx", StringComparison.OrdinalIgnoreCase))
                        slice.IsTx = v == "1";
                    else if (k.Equals("index_letter", StringComparison.OrdinalIgnoreCase))
                        slice.Letter = v.ToUpperInvariant();
                }

                NotifySlices();
            }
        }
        else if (body.StartsWith("transmit ", StringComparison.OrdinalIgnoreCase))
        {
            var tokens = body.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            for (int i = 1; i < tokens.Length; i++)
            {
                int eq = tokens[i].IndexOf('=');
                if (eq <= 0 || eq >= tokens[i].Length - 1) continue;

                string k = tokens[i][..eq];
                string v = tokens[i][(eq + 1)..];

                if (k.Equals("rfpower", StringComparison.OrdinalIgnoreCase) && int.TryParse(v, out int pwr))
                {
                    CurrentRfPower = pwr;
                    RfPowerChanged?.Invoke(pwr);
                }
            }
        }
        else if (body.StartsWith("interlock ", StringComparison.OrdinalIgnoreCase))
        {
            if (body.Contains("state=TRANSMITTING", StringComparison.OrdinalIgnoreCase))
            {
                IsTransmitting = true;
                TransmitStateChanged?.Invoke(true);
            }
            else if (body.Contains("state=READY", StringComparison.OrdinalIgnoreCase) ||
                     body.Contains("state=RECEIVE", StringComparison.OrdinalIgnoreCase))
            {
                IsTransmitting = false;
                TransmitStateChanged?.Invoke(false);
            }
        }
    }

    private void NotifySlices()
    {
        var activeSlices = _slices.Values
            .Where(s => s.InUse)
            .OrderBy(s => s.Letter)
            .ToList();

        SlicesUpdated?.Invoke(activeSlices);
    }

    public void Dispose() => Disconnect();
}
