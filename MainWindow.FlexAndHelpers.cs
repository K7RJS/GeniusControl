using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace GeniusControl;

public partial class MainWindow
{
    private void RenderFlexSlices(IReadOnlyList<FlexSliceInfo> slices)
    {
        FlexSlicesPanel.Children.Clear();

        if (slices.Count == 0)
        {
            AddSliceChip("A", "--- (---)", isTx: false, isDim: true);
            return;
        }

        foreach (var s in slices)
        {
            string label = $"{s.FreqMhz} ({s.Mode}){(s.IsTx ? " [TX]" : "")}";
            AddSliceChip(s.Letter, label, s.IsTx, isDim: false);
        }
    }

    private void AddSliceChip(string letter, string text, bool isTx, bool isDim)
    {
        Color accent = letter switch
        {
            "A" => Color.FromRgb(76, 194, 255),
            "B" => Color.FromRgb(255, 185, 0),
            "C" => Color.FromRgb(74, 235, 114),
            "D" => Color.FromRgb(216, 140, 255),
            _   => Color.FromRgb(185, 185, 190)
        };

        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock
        {
            Text = $"SLICE {letter}: ",
            Foreground = new SolidColorBrush(accent),
            FontWeight = FontWeights.Bold,
            FontSize = 11
        });
        row.Children.Add(new TextBlock
        {
            Text = text,
            Foreground = isDim ? DimText : Brushes.White,
            FontWeight = FontWeights.Bold,
            FontSize = 11
        });

        var chip = new Border
        {
            Background = isTx
                ? new SolidColorBrush(Color.FromRgb(95, 28, 20))
                : new SolidColorBrush(Color.FromRgb(36, 42, 50)),
            BorderBrush = isTx ? BypBorder : new SolidColorBrush(Color.FromRgb(58, 68, 82)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(3),
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 1, 8, 1),
            Child = row
        };

        FlexSlicesPanel.Children.Add(chip);
    }

    private async void WatchdogTimer_Tick(object? sender, EventArgs e)
    {
        if (_flexWantConnected && !_flex.IsConnected && !_flexReconnecting && !string.IsNullOrWhiteSpace(FlexIpBox.Text))
        {
            _flexReconnecting = true;
            try { await _flex.ConnectAsync(FlexIpBox.Text.Trim()); }
            catch { }
            finally { _flexReconnecting = false; }
        }

        if (_pgxlWantConnected && !_pgxl.IsConnected && !_pgxlReconnecting && !string.IsNullOrWhiteSpace(PgxlIpBox.Text))
        {
            _pgxlReconnecting = true;
            try { await InitializePgxlSessionAsync(); }
            catch { }
            finally { _pgxlReconnecting = false; }
        }

        if (_tgxlWantConnected && !_tgxl.IsConnected && !_tgxlReconnecting && !string.IsNullOrWhiteSpace(TgxlIpBox.Text))
        {
            _tgxlReconnecting = true;
            try { await InitializeTgxlSessionAsync(); }
            catch { }
            finally { _tgxlReconnecting = false; }
        }
    }

    private void WireEvents()
    {
        _flex.ConnectionChanged += connected => Dispatcher.Invoke(() =>
        {
            FlexLed.Fill = new SolidColorBrush(connected ? Colors.LimeGreen : Colors.Crimson);
            FlexConnectBtn.Content = connected ? "Disconnect" : "Connect";
            if (!connected)
            {
                RenderFlexSlices([]);
                FlexDriveText.Text = "-- W";
                FlexTxText.Text = "RX";
                FlexTxBadge.Background = DimBg;
                FlexTxBadge.BorderBrush = DimBorder;
            }
        });

        _flex.SlicesUpdated += slices => Dispatcher.Invoke(() => RenderFlexSlices(slices));

        _flex.RfPowerChanged += pwr => Dispatcher.Invoke(async () =>
        {
            FlexDriveText.Text = $"{pwr} W";
            int cap = int.TryParse(MaxDriveBox.Text, out int v) ? v : 50;
            bool overLimit = AutoDriveLimitChk.IsChecked == true && _pgxlOperateActive == true && pwr > cap;
            FlexDriveText.Foreground = overLimit ? Brushes.OrangeRed : new SolidColorBrush(Color.FromRgb(34, 214, 78));

            if (overLimit) await EnforceFlexDriveCapAsync();
        });

        _flex.TransmitStateChanged += isTx => Dispatcher.Invoke(() =>
        {
            if (isTx) _trayAndIdle.RecordActivity();
            FlexTxText.Text = isTx ? "TX" : "RX";
            FlexTxBadge.Background = isTx ? BypBg : DimBg;
            FlexTxBadge.BorderBrush = isTx ? BypBorder : DimBorder;
            FlexTxText.Foreground = isTx ? Brushes.White : DimText;
        });

        _flex.RawLineReceived += line => AppendLog($"[FLEX] {line}");

        _pgxl.ConnectionChanged += connected => Dispatcher.Invoke(() =>
        {
            PgxlLed.Fill = new SolidColorBrush(connected ? Colors.LimeGreen : Colors.Crimson);
            PgxlConnectBtn.Content = connected ? "Disconnect" : "Connect";
            if (!connected)
            {
                PgxlVerText.Text = "Disconnected";
                PgxlStateText.Text = "---";
                PgxlDrainReadout.Text = "0.0 A (0.0 V)";
                PgxlDrainLedBar.Value = 0;
                _pgxlOperateActive = null;
                _pgxlState.Clear();
                UpdateBandGridHighlight(_pgxlBandPillsA, null, BandCyanBg, BandCyanBorder);
                UpdateBandGridHighlight(_pgxlBandPillsB, null, BandAmberBg, BandAmberBorder);
                ClearSafetyAlert(isPgxl: true, isTgxl: false);
                RefreshPgxlButtons();
                _trayAndIdle.UpdateAmplifierStatus(false, null, "Disconnected");
            }
        });

        _pgxl.VersionReceived += ver => Dispatcher.Invoke(() => PgxlVerText.Text = $"v{ver}");
        _pgxl.RawLineReceived += line => AppendLog($"[PGXL] {line}");
        _pgxl.StatusReceived += dict => Dispatcher.Invoke(() => UpdatePgxlUi(dict));

        _tgxl.ConnectionChanged += connected => Dispatcher.Invoke(() =>
        {
            TgxlLed.Fill = new SolidColorBrush(connected ? Colors.LimeGreen : Colors.Crimson);
            TgxlConnectBtn.Content = connected ? "Disconnect" : "Connect";
            if (!connected)
            {
                TgxlVerText.Text = "Disconnected";
                _tgxlModeA = "NONE"; _tgxlModeB = "NONE";
                _tgxlAntA = "NONE"; _tgxlAntB = "NONE";
                _lastBandA = string.Empty; _lastBandB = string.Empty;
                _relaysA = ("0", "0", "0"); _relaysB = ("0", "0", "0");
                _tgxlState.Clear();
                ClearSafetyAlert(isPgxl: false, isTgxl: true);
                RefreshAllTgxlPorts();
            }
        });

        _tgxl.VersionReceived += ver => Dispatcher.Invoke(() => TgxlVerText.Text = $"v{ver}");
        _tgxl.RawLineReceived += line => AppendLog($"[TGXL] {line}");
        _tgxl.StatusReceived += dict => Dispatcher.Invoke(() => UpdateTgxlUi(dict));
    }

    private void AppendLog(string msg)
    {
        Dispatcher.Invoke(() =>
        {
            LogBox.AppendText($"{DateTime.Now:HH:mm:ss} {msg}\r\n");
            if (LogBox.LineCount > 250)
                LogBox.Text = LogBox.Text[(LogBox.Text.IndexOf('\n') + 1)..];
            LogBox.ScrollToEnd();
        });
    }

    private async void AutoDriveLimit_Changed(object sender, RoutedEventArgs e)
    {
        SaveCurrentSettings();
        if (AutoDriveLimitChk.IsChecked == true && _pgxlOperateActive == true)
            await EnforceFlexDriveCapAsync();
    }

    private async void MaxDriveBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(MaxDriveBox.Text, out int val)) val = 50;
        val = Math.Clamp(val, 1, 100);
        MaxDriveBox.Text = val.ToString();
        SaveCurrentSettings();

        if (AutoDriveLimitChk.IsChecked == true && _pgxlOperateActive == true)
            await EnforceFlexDriveCapAsync();
    }

    private async Task EnforceFlexDriveCapAsync()
    {
        if (!_flex.IsConnected || AutoDriveLimitChk.IsChecked != true) return;
        int cap = int.TryParse(MaxDriveBox.Text, out int v) ? Math.Clamp(v, 1, 100) : 50;
        if (_flex.CurrentRfPower < 0 || _flex.CurrentRfPower > cap)
        {
            AppendLog($"[Drive Limiter] PGXL in OPERATE -> capping FLEX TX drive to {cap} W");
            await _flex.EnforceDriveLimitAsync(cap);
        }
    }

    private void TriggerSafetyAlert(string message, bool isPgxl, bool isTgxl)
    {
        if (isPgxl) PgxlCardBorder.BorderBrush = AlertCardBorder;
        if (isTgxl) TgxlCardBorder.BorderBrush = AlertCardBorder;

        if (!_alertDismissed)
        {
            AlertText.Text = $"⚠ {message}";
            AlertBanner.Visibility = Visibility.Visible;
        }

        if ((DateTime.UtcNow - _lastBeepUtc).TotalSeconds >= 5)
        {
            _lastBeepUtc = DateTime.UtcNow;
            SystemSounds.Exclamation.Play();
        }
    }

    private void ClearSafetyAlert(bool isPgxl, bool isTgxl)
    {
        if (isPgxl) PgxlCardBorder.BorderBrush = NormalCardBorder;
        if (isTgxl) TgxlCardBorder.BorderBrush = NormalCardBorder;

        if (PgxlCardBorder.BorderBrush == NormalCardBorder && TgxlCardBorder.BorderBrush == NormalCardBorder)
        {
            AlertBanner.Visibility = Visibility.Collapsed;
            _alertDismissed = false;
        }
    }

    private void DismissAlert_Click(object sender, RoutedEventArgs e)
    {
        _alertDismissed = true;
        AlertBanner.Visibility = Visibility.Collapsed;
    }

    private void ApplyAntennaLabelsFromSettings()
    {
        TgxlAnt1BtnA.Content = string.IsNullOrWhiteSpace(_settings.Ant1NameA) ? "ANT 1" : _settings.Ant1NameA;
        TgxlAnt2BtnA.Content = string.IsNullOrWhiteSpace(_settings.Ant2NameA) ? "ANT 2" : _settings.Ant2NameA;
        TgxlAnt1BtnB.Content = string.IsNullOrWhiteSpace(_settings.Ant1NameB) ? "ANT 1" : _settings.Ant1NameB;
        TgxlAnt2BtnB.Content = string.IsNullOrWhiteSpace(_settings.Ant2NameB) ? "ANT 2" : _settings.Ant2NameB;
    }

    private void RenameAntBtn_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string tag) return;
        e.Handled = true;

        string currentLabel = btn.Content?.ToString() ?? "ANT";
        string? newLabel = PromptForLabel($"Rename Antenna Button ({tag.Split('|')[0]})", currentLabel);
        if (newLabel == null) return;

        string clean = string.IsNullOrWhiteSpace(newLabel)
            ? (tag.EndsWith("1") ? "ANT 1" : "ANT 2")
            : newLabel.Trim();

        btn.Content = clean;

        if (ReferenceEquals(btn, TgxlAnt1BtnA)) _settings.Ant1NameA = clean;
        else if (ReferenceEquals(btn, TgxlAnt2BtnA)) _settings.Ant2NameA = clean;
        else if (ReferenceEquals(btn, TgxlAnt1BtnB)) _settings.Ant1NameB = clean;
        else if (ReferenceEquals(btn, TgxlAnt2BtnB)) _settings.Ant2NameB = clean;

        SaveCurrentSettings();
    }

    private string? PromptForLabel(string title, string initialText)
    {
        string? result = null;
        var dlg = new Window
        {
            Title = title, Width = 340, Height = 155,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this,
            ResizeMode = ResizeMode.NoResize,
            Background = new SolidColorBrush(Color.FromRgb(37, 37, 38)), Foreground = Brushes.White
        };

        var stack = new StackPanel { Margin = new Thickness(14) };
        stack.Children.Add(new TextBlock
        {
            Text = "Enter custom antenna label (leave blank to reset):",
            Foreground = new SolidColorBrush(Color.FromRgb(204, 204, 204)),
            Margin = new Thickness(0, 0, 0, 8)
        });

        var input = new TextBox { Text = initialText, MaxLength = 22, Margin = new Thickness(0, 0, 0, 12) };
        input.SelectAll();
        stack.Children.Add(input);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        var okBtn = new Button
        {
            Content = "Save", Width = 75, IsDefault = true,
            Background = new SolidColorBrush(Color.FromRgb(0, 90, 158)),
            BorderBrush = new SolidColorBrush(Color.FromRgb(56, 151, 232)), Foreground = Brushes.White
        };
        var cancelBtn = new Button { Content = "Cancel", Width = 75, IsCancel = true };

        okBtn.Click += (_, _) => { result = input.Text; dlg.DialogResult = true; };
        btnRow.Children.Add(okBtn);
        btnRow.Children.Add(cancelBtn);
        stack.Children.Add(btnRow);

        dlg.Content = stack;
        dlg.Loaded += (_, _) => input.Focus();
        return dlg.ShowDialog() == true ? result : null;
    }

    private void SaveRelayPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string p) return;

        string band = ResolveTgxlBandName(_tgxlState.GetValueOrDefault($"band{p}", "0"), _tgxlState.GetValueOrDefault($"freq{p}", "0.000"));
        string ant = p == "A" ? _tgxlAntA : _tgxlAntB;
        if (string.IsNullOrEmpty(band) || ant is not ("1" or "2"))
        {
            AppendLog($"[Preset] Cannot save Port {p}: band or antenna is unknown.");
            return;
        }

        var relays = p == "A" ? _relaysA : _relaysB;
        int.TryParse(relays.c1, out int c1);
        int.TryParse(relays.l, out int l);
        int.TryParse(relays.c2, out int c2);

        var dict = p == "A" ? _settings.RelayPresetsA : _settings.RelayPresetsB;
        dict[$"{band}|{ant}"] = new RelayPreset { C1 = c1, L = l, C2 = c2 };

        SaveCurrentSettings();
        AppendLog($"[Preset] Saved Port {p} [{band} / ANT {ant}] -> C1={c1}, L={l}, C2={c2}");
        RefreshAllTgxlPorts();
    }

    private async void RecallRelayPreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string p || !_tgxl.IsConnected) return;

        string band = ResolveTgxlBandName(_tgxlState.GetValueOrDefault($"band{p}", "0"), _tgxlState.GetValueOrDefault($"freq{p}", "0.000"));
        string ant = p == "A" ? _tgxlAntA : _tgxlAntB;
        var dict = p == "A" ? _settings.RelayPresetsA : _settings.RelayPresetsB;

        if (!dict.TryGetValue($"{band}|{ant}", out var target)) return;

        var current = p == "A" ? _relaysA : _relaysB;
        int.TryParse(current.c1, out int curC1);
        int.TryParse(current.l, out int curL);
        int.TryParse(current.c2, out int curC2);

        string ch = p == "A" ? "1" : "2";
        AppendLog($"[Preset] Recalling Port {p} [{band} / ANT {ant}] -> C1={target.C1}, L={target.L}, C2={target.C2}");

        await _tgxl.SendCommandAsync($"activate ch={ch}");
        await StepRelayToTargetAsync(1, curC1, target.C1);
        await StepRelayToTargetAsync(2, curL, target.L);
        await StepRelayToTargetAsync(3, curC2, target.C2);
        await _tgxl.SendCommandAsync("status");
    }

    private async Task StepRelayToTargetAsync(int relayId, int currentVal, int targetVal)
    {
        int diff = Math.Clamp(targetVal - currentVal, -16, 16);
        if (diff == 0) return;

        int dir = diff > 0 ? 1 : -1;
        for (int i = 0; i < Math.Abs(diff); i++)
        {
            await _tgxl.SendCommandAsync($"tune relay={relayId} move={dir}");
            await Task.Delay(35);
        }
    }

    private void BuildBandGrids()
    {
        PopulateBandGrid(PgxlBandGridA, _pgxlBandPillsA, null);
        PopulateBandGrid(PgxlBandGridB, _pgxlBandPillsB, null);
        PopulateBandGrid(TgxlBandGridA, _tgxlBandPillsA, "A");
        PopulateBandGrid(TgxlBandGridB, _tgxlBandPillsB, "B");
    }

    private void PopulateBandGrid(System.Windows.Controls.Primitives.UniformGrid grid, Dictionary<string, Border> map, string? portRuleOwner)
    {
        grid.Children.Clear();
        map.Clear();

        foreach (string band in AmateurBands)
        {
            var txt = new TextBlock
            {
                Text = FormatBandPillLabel(band, portRuleOwner),
                FontSize = 10, FontWeight = FontWeights.Bold, Foreground = BandDimText,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
            };

            var pill = new Border
            {
                Background = BandDimBg, BorderBrush = BandDimBorder, BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(2), Margin = new Thickness(1.5), Padding = new Thickness(2, 2.5, 2, 2.5),
                Child = txt
            };

            if (!string.IsNullOrEmpty(portRuleOwner))
            {
                pill.Cursor = Cursors.Hand;
                pill.ToolTip = $"Click to cycle auto-antenna rule for {band} on Port {portRuleOwner} (None → ANT 1 → ANT 2)";
                string capturedPort = portRuleOwner;
                string capturedBand = band;
                pill.MouseLeftButtonUp += async (_, _) => await CycleBandAntennaRuleAsync(capturedPort, capturedBand);
            }

            map[band] = pill;
            grid.Children.Add(pill);
        }
    }

    private string FormatBandPillLabel(string band, string? port)
    {
        if (string.IsNullOrEmpty(port)) return band;
        var rules = port == "A" ? _settings.BandAntRulesA : _settings.BandAntRulesB;
        return rules.TryGetValue(band, out string? ant) && ant is "1" or "2" ? $"{band}·{ant}" : band;
    }

    private async Task CycleBandAntennaRuleAsync(string port, string band)
    {
        var rules = port == "A" ? _settings.BandAntRulesA : _settings.BandAntRulesB;
        rules.TryGetValue(band, out string? current);

        string? next = current switch { null or "" => "1", "1" => "2", _ => null };
        if (next == null) rules.Remove(band); else rules[band] = next;

        SaveCurrentSettings();
        AppendLog($"[Auto-Ant] Port {port} {band} -> {(next == null ? "Manual (No rule)" : $"ANT {next}")}");
        RefreshAllTgxlPorts();

        string currentActiveBand = port == "A" ? _lastBandA : _lastBandB;
        if (!string.IsNullOrEmpty(next) && currentActiveBand.Equals(band, StringComparison.OrdinalIgnoreCase))
            await ApplyAutoAntennaForPortAsync(port, band, next);
    }

    private async Task ApplyAutoAntennaForPortAsync(string port, string band, string antNum)
    {
        string currentAnt = port == "A" ? _tgxlAntA : _tgxlAntB;
        if (currentAnt == antNum) return;

        if (port == "A") _tgxlAntA = antNum; else _tgxlAntB = antNum;
        RefreshAllTgxlPorts();
        AppendLog($"[Auto-Ant] Port {port} tuned to {band} -> switching to ANT {antNum}");

        if (_tgxl.IsConnected)
        {
            string ch = port == "A" ? "1" : "2";
            await _tgxl.SendCommandAsync($"activate ch={ch}");
            await _tgxl.SendCommandAsync($"activate ant={antNum}");
            await _tgxl.SendCommandAsync("status");
        }
    }

    private void UpdateBandGridHighlight(Dictionary<string, Border> map, string? activeBand, SolidColorBrush litBg, SolidColorBrush litBorder, string? portRuleOwner = null)
    {
        var rules = portRuleOwner == "A" ? _settings.BandAntRulesA :
                    portRuleOwner == "B" ? _settings.BandAntRulesB : null;

        foreach (var kv in map)
        {
            bool isLit = !string.IsNullOrEmpty(activeBand) && kv.Key.Equals(activeBand, StringComparison.OrdinalIgnoreCase);
            string? assignedAnt = null;
            bool hasRule = rules != null && rules.TryGetValue(kv.Key, out assignedAnt) && assignedAnt is "1" or "2";

            kv.Value.Background = isLit ? litBg : BandDimBg;
            kv.Value.BorderBrush = isLit ? litBorder : (hasRule ? (assignedAnt == "1" ? AntBorder : BandAmberBorder) : BandDimBorder);

            if (kv.Value.Child is TextBlock tb)
            {
                tb.Text = FormatBandPillLabel(kv.Key, portRuleOwner);
                tb.Foreground = isLit ? Brushes.White : (hasRule ? new SolidColorBrush(Color.FromRgb(210, 215, 225)) : BandDimText);
            }
        }
    }

    private static string ResolvePgxlBandName(string rawBand)
    {
        if (string.IsNullOrWhiteSpace(rawBand) || rawBand == "0" || rawBand == "-" || rawBand == "---") return string.Empty;
        string b = rawBand.Trim().ToLowerInvariant();
        if (b.EndsWith("m") && AmateurBands.Contains(b)) return b;
        if (int.TryParse(b, out int meters) && AmateurBands.Contains($"{meters}m")) return $"{meters}m";
        return string.Empty;
    }

    private static string ResolveTgxlBandName(string rawBand, string rawFreqKhz)
    {
        if (double.TryParse(rawFreqKhz, out double f) && f > 0)
        {
            if (f > 1_000_000) f /= 1000.0;
            string fromFreq = f switch
            {
                >= 1800 and <= 2000   => "160m",
                >= 3500 and <= 4000   => "80m",
                >= 5300 and <= 5410   => "60m",
                >= 7000 and <= 7300   => "40m",
                >= 10100 and <= 10150 => "30m",
                >= 14000 and <= 14350 => "20m",
                >= 18068 and <= 18168 => "17m",
                >= 21000 and <= 21450 => "15m",
                >= 24890 and <= 24990 => "12m",
                >= 28000 and <= 29700 => "10m",
                >= 50000 and <= 54000 => "6m",
                _ => string.Empty
            };
            if (!string.IsNullOrEmpty(fromFreq)) return fromFreq;
        }

        if (!string.IsNullOrWhiteSpace(rawBand) && rawBand != "---" && rawBand != "-")
        {
            string b = rawBand.Trim().ToLowerInvariant();
            if (b.EndsWith("m") && AmateurBands.Contains(b)) return b;
            if (int.TryParse(b, out int code))
            {
                return code switch
                {
                    1 => "6m", 2 => "10m", 3 => "12m", 4 => "15m", 5 => "17m", 6 => "20m",
                    7 => "30m", 8 => "40m", 9 => "60m", 10 => "80m", 11 => "160m", _ => string.Empty
                };
            }
        }
        return string.Empty;
    }

    private static void SetButtonLit(Button btn, bool isLit, SolidColorBrush activeBg, SolidColorBrush activeBorder)
    {
        btn.Background = isLit ? activeBg : DimBg;
        btn.BorderBrush = isLit ? activeBorder : DimBorder;
        btn.Foreground = isLit ? Brushes.White : DimText;
    }

    private async void SafeTune_Click(object sender, RoutedEventArgs e)
    {
        if (_safeTuneInProgress) return;
        if (sender is not Button btn || btn.Tag is not string port) return;

        _trayAndIdle.RecordActivity();
        _safeTuneInProgress = true;
        bool wasPgxlOperating = _pgxl.IsConnected && _pgxlOperateActive == true;

        Button activeSafeBtn = port == "A" ? SafeTuneBtnA : SafeTuneBtnB;
        activeSafeBtn.Background = SafeTuneBusyBg;
        activeSafeBtn.BorderBrush = SafeTuneBusyBorder;
        activeSafeBtn.Content = $"TUNING {port}...";
        SafeTuneBtnA.IsEnabled = false;
        SafeTuneBtnB.IsEnabled = false;

        try
        {
            AppendLog($"[Smart Safe-Tune] Starting on Port {port}...");

            if (_pgxl.IsConnected)
            {
                _pgxlOperateActive = false;
                PgxlStateText.Text = "STANDBY (TUNING)";
                RefreshPgxlButtons();
                await _pgxl.SendCommandAsync("operate set=0");
                await Task.Delay(180);
            }

            if (_tgxl.IsConnected)
            {
                string ch = port == "A" ? "1" : "2";
                await _tgxl.SendCommandAsync($"activate ch={ch}");
                await Task.Delay(80);
                await _tgxl.SendCommandAsync("bypass set=0");
                await _tgxl.SendCommandAsync("operate set=1");
                await _tgxl.SendCommandAsync("autotune");

                await Task.Delay(400);
                var deadline = DateTime.UtcNow.AddSeconds(15);
                bool sawTuningActive = false;

                while (DateTime.UtcNow < deadline && _tgxl.IsConnected)
                {
                    await _tgxl.SendCommandAsync("status");
                    await Task.Delay(250);

                    string tuningFlag = _tgxlState.GetValueOrDefault("tuning", "0");
                    if (tuningFlag == "1") sawTuningActive = true;
                    else if (sawTuningActive && tuningFlag == "0") break;
                    else if (!sawTuningActive && (DateTime.UtcNow - deadline.AddSeconds(-15)).TotalSeconds > 2.5) break;
                }
            }

            if (wasPgxlOperating && _pgxl.IsConnected)
            {
                await Task.Delay(200);
                AppendLog("[Smart Safe-Tune] Restoring PGXL to OPERATE.");
                await EnforceFlexDriveCapAsync();
                _pgxlOperateActive = true;
                PgxlStateText.Text = "OPERATE";
                RefreshPgxlButtons();
                await _pgxl.SendCommandAsync("operate set=1");
                await Task.Delay(150);
                await _pgxl.SendCommandAsync("status");
            }
        }
        finally
        {
            SafeTuneBtnA.Background = SafeTuneIdleBg; SafeTuneBtnA.BorderBrush = SafeTuneIdleBorder; SafeTuneBtnA.Content = "SAFE TUNE A";
            SafeTuneBtnB.Background = SafeTuneIdleBg; SafeTuneBtnB.BorderBrush = SafeTuneIdleBorder; SafeTuneBtnB.Content = "SAFE TUNE B";
            SafeTuneBtnA.IsEnabled = true; SafeTuneBtnB.IsEnabled = true;
            _safeTuneInProgress = false;
        }
    }

    private async void PgxlOperate_Click(object sender, RoutedEventArgs e)
    {
        _trayAndIdle.RecordActivity();
        await EnforceFlexDriveCapAsync();
        _pgxlOperateActive = true;
        PgxlStateText.Text = "OPERATE";
        RefreshPgxlButtons();
        _trayAndIdle.UpdateAmplifierStatus(_pgxl.IsConnected, true, "OPERATE");
        if (_pgxl.IsConnected)
        {
            await _pgxl.SendCommandAsync("operate set=1");
            await Task.Delay(150);
            await _pgxl.SendCommandAsync("status");
        }
    }

    private async void PgxlStandby_Click(object sender, RoutedEventArgs e)
    {
        _pgxlOperateActive = false;
        PgxlStateText.Text = "STANDBY";
        RefreshPgxlButtons();
        _trayAndIdle.UpdateAmplifierStatus(_pgxl.IsConnected, false, "STANDBY");
        if (_pgxl.IsConnected)
        {
            await _pgxl.SendCommandAsync("operate set=0");
            await Task.Delay(150);
            await _pgxl.SendCommandAsync("status");
        }
    }

    private async void PgxlReset_Click(object sender, RoutedEventArgs e)
    {
        ClearSafetyAlert(isPgxl: true, isTgxl: false);
        if (_pgxl.IsConnected) await _pgxl.SendCommandAsync("alarm reset");
    }

    private void RefreshPgxlButtons()
    {
        SetButtonLit(PgxlOperateBtn, _pgxlOperateActive == true, OperBg, OperBorder);
        SetButtonLit(PgxlStandbyBtn, _pgxlOperateActive == false, StbyBg, StbyBorder);
    }

    private async void UpdatePgxlUi(Dictionary<string, string> incoming)
    {
        foreach (var kv in incoming) _pgxlState[kv.Key] = kv.Value;

        string resolvedA = ResolvePgxlBandName(_pgxlState.GetValueOrDefault("bandA", "0"));
        string resolvedB = ResolvePgxlBandName(_pgxlState.GetValueOrDefault("bandB", "0"));

        UpdateBandGridHighlight(_pgxlBandPillsA, resolvedA, BandCyanBg, BandCyanBorder);
        UpdateBandGridHighlight(_pgxlBandPillsB, resolvedB, BandAmberBg, BandAmberBorder);

        string fwdDbmStr = _pgxlState.GetValueOrDefault("fwd", "0");
        double fwdWatts = (double.TryParse(fwdDbmStr, out double fwdDbm) && fwdDbm > 33.0)
            ? Math.Round(Math.Pow(10.0, (fwdDbm - 30.0) / 10.0), 0) : 0;

        if (fwdWatts > 5) _trayAndIdle.RecordActivity();

        string swrStr = _pgxlState.GetValueOrDefault("swr", "-60.0");
        double swrVal = 1.0;
        string swrDisplay = "1.0 : 1";
        if (double.TryParse(swrStr, out double parsedSwr) && parsedSwr >= 1.0)
        {
            swrVal = parsedSwr;
            swrDisplay = $"{swrVal:F2} : 1";
        }

        double.TryParse(_pgxlState.GetValueOrDefault("id", "0.0"), out double idAmps);
        double.TryParse(_pgxlState.GetValueOrDefault("peakid", "0.0"), out double peakIdAmps);
        double.TryParse(_pgxlState.GetValueOrDefault("vdd", "0.0"), out double vddVolts);
        double effectiveId = Math.Max(idAmps, peakIdAmps);

        string tempStr = _pgxlState.GetValueOrDefault("temp", "--");
        string vacStr  = _pgxlState.GetValueOrDefault("vac", "--");

        PgxlBandText.Text = $"A: {(string.IsNullOrEmpty(resolvedA) ? "---" : resolvedA)}  |  B: {(string.IsNullOrEmpty(resolvedB) ? "---" : resolvedB)}";
        PgxlHealthText.Text = $"{tempStr}°C / {vacStr}V";
        PgxlFwdReadout.Text = $"{fwdWatts:0} W";
        PgxlSwrReadout.Text = swrDisplay;
        PgxlDrainReadout.Text = $"{effectiveId:F1} A ({vddVolts:F1} V)";

        PgxlFwdLedBar.Value = fwdWatts;
        PgxlSwrLedBar.Value = swrVal;
        PgxlDrainLedBar.Value = effectiveId;

        string stateUpper = _pgxlState.GetValueOrDefault("state", "---").ToUpperInvariant();
        if (incoming.TryGetValue("state", out string? newState) && !_safeTuneInProgress)
        {
            stateUpper = newState.ToUpperInvariant();
            if (stateUpper == "TRANSMIT") _trayAndIdle.RecordActivity();

            bool wasOperate = _pgxlOperateActive == true;
            bool isStandby = stateUpper is "STANDBY" or "STBY" or "0";
            _pgxlOperateActive = !isStandby;
            PgxlStateText.Text = stateUpper;
            RefreshPgxlButtons();
            _trayAndIdle.UpdateAmplifierStatus(_pgxl.IsConnected, _pgxlOperateActive, stateUpper);

            if (!wasOperate && _pgxlOperateActive == true)
                await EnforceFlexDriveCapAsync();
        }

        bool isFault = stateUpper.Contains("FAULT") || stateUpper.Contains("ALARM") || stateUpper.Contains("ERROR");
        bool highSwr = swrVal > 2.2;
        bool highTemp = double.TryParse(tempStr, out double tempC) && tempC >= 55.0;

        if (isFault) TriggerSafetyAlert($"PGXL FAULT / ALARM ({stateUpper}) — Click RESET ALARM", isPgxl: true, isTgxl: false);
        else if (highSwr) TriggerSafetyAlert($"PGXL HIGH SWR DETECTED ({swrVal:F2} : 1)", isPgxl: true, isTgxl: false);
        else if (highTemp) TriggerSafetyAlert($"PGXL HIGH TEMPERATURE ({tempC:F1}°C)", isPgxl: true, isTgxl: false);
        else ClearSafetyAlert(isPgxl: true, isTgxl: false);
    }

    private async void TgxlPortCmd_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string tag) return;
        var parts = tag.Split('|');
        if (parts.Length != 2) return;

        string p = parts[0];
        string raw = parts[1];
        string ch = p == "A" ? "1" : "2";

        if (raw == "operate=1")
        {
            if (p == "A") _tgxlModeA = "OPER"; else _tgxlModeB = "OPER";
            RefreshAllTgxlPorts();
            if (_tgxl.IsConnected)
            {
                await _tgxl.SendCommandAsync($"activate ch={ch}");
                await _tgxl.SendCommandAsync("bypass set=0");
                await _tgxl.SendCommandAsync("operate set=1");
                await _tgxl.SendCommandAsync("status");
            }
        }
        else if (raw == "operate=0")
        {
            if (p == "A") _tgxlModeA = "STBY"; else _tgxlModeB = "STBY";
            RefreshAllTgxlPorts();
            if (_tgxl.IsConnected)
            {
                await _tgxl.SendCommandAsync($"activate ch={ch}");
                await _tgxl.SendCommandAsync("bypass set=0");
                await _tgxl.SendCommandAsync("operate set=0");
                await _tgxl.SendCommandAsync("status");
            }
        }
        else if (raw == "bypass=1")
        {
            if (p == "A") _tgxlModeA = "BYP"; else _tgxlModeB = "BYP";
            RefreshAllTgxlPorts();
            if (_tgxl.IsConnected)
            {
                await _tgxl.SendCommandAsync($"activate ch={ch}");
                await _tgxl.SendCommandAsync("bypass set=1");
                await _tgxl.SendCommandAsync("status");
            }
        }
        else if (raw == "autotune")
        {
            if (_tgxl.IsConnected)
            {
                await _tgxl.SendCommandAsync($"activate ch={ch}");
                await _tgxl.SendCommandAsync("autotune");
            }
        }
        else if (raw.StartsWith("activate ant="))
        {
            string antNum = raw.Split('=')[1];
            if (p == "A") _tgxlAntA = antNum; else _tgxlAntB = antNum;
            RefreshAllTgxlPorts();
            if (_tgxl.IsConnected)
            {
                await _tgxl.SendCommandAsync($"activate ch={ch}");
                await _tgxl.SendCommandAsync($"activate ant={antNum}");
                await _tgxl.SendCommandAsync("status");
            }
        }
        else if (raw.StartsWith("tune "))
        {
            var tParts = raw.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tParts.Length == 3 && _tgxl.IsConnected)
            {
                string relayId = tParts[1].ToLowerInvariant() switch { "c1" => "1", "l" => "2", "c2" => "3", _ => "1" };
                await _tgxl.SendCommandAsync($"activate ch={ch}");
                await _tgxl.SendCommandAsync($"tune relay={relayId} move={tParts[2]}");
                await _tgxl.SendCommandAsync("status");
            }
        }
    }

    private async void UpdateTgxlUi(Dictionary<string, string> incoming)
    {
        foreach (var kv in incoming) _tgxlState[kv.Key] = kv.Value;

        bool hasGlobalState = _tgxlState.TryGetValue("state", out string? globalState);
        bool hasGlobalByp   = _tgxlState.TryGetValue("bypass", out string? globalByp);

        if (hasGlobalState || hasGlobalByp || _tgxlState.ContainsKey("bypassA"))
        {
            string bypA = _tgxlState.GetValueOrDefault("bypassA", globalByp ?? "0");
            if (bypA == "1") _tgxlModeA = "BYP";
            else if (globalState == "1") _tgxlModeA = "OPER";
            else if (globalState == "0") _tgxlModeA = "STBY";
        }

        if (hasGlobalState || hasGlobalByp || _tgxlState.ContainsKey("bypassB"))
        {
            string bypB = _tgxlState.GetValueOrDefault("bypassB", globalByp ?? "0");
            if (bypB == "1") _tgxlModeB = "BYP";
            else if (globalState == "1") _tgxlModeB = "OPER";
            else if (globalState == "0") _tgxlModeB = "STBY";
        }

        if (_tgxlState.TryGetValue("antA", out string? antA))
        {
            if (antA == "0" && _tgxlState.GetValueOrDefault("bandA", "0") != "0") _tgxlAntA = "1";
            else if (antA == "1") _tgxlAntA = "2";
        }
        if (_tgxlState.TryGetValue("antB", out string? antB))
        {
            if (antB == "0" && _tgxlState.GetValueOrDefault("bandB", "0") != "0") _tgxlAntB = "1";
            else if (antB == "1") _tgxlAntB = "2";
        }

        if (_tgxlState.TryGetValue("relayC1", out string? c1) &&
            _tgxlState.TryGetValue("relayL", out string? l) &&
            _tgxlState.TryGetValue("relayC2", out string? c2))
        {
            string activeCh = _tgxlState.GetValueOrDefault("active", "1");
            if (activeCh == "2") _relaysB = (c1, l, c2); else _relaysA = (c1, l, c2);
        }

        bool isTuning = _tgxlState.GetValueOrDefault("tuning", "0") == "1";
        string swrStr = _tgxlState.GetValueOrDefault("swr", "-60.0");
        if (!isTuning && double.TryParse(swrStr, out double tgxlSwr) && tgxlSwr > 2.2)
            TriggerSafetyAlert($"TGXL HIGH SWR DETECTED ({tgxlSwr:F2} : 1)", isPgxl: false, isTgxl: true);
        else
            ClearSafetyAlert(isPgxl: false, isTgxl: true);

        RefreshAllTgxlPorts();

        string currentBandA = ResolveTgxlBandName(_tgxlState.GetValueOrDefault("bandA", "0"), _tgxlState.GetValueOrDefault("freqA", "0.000"));
        if (!string.IsNullOrEmpty(currentBandA) && !currentBandA.Equals(_lastBandA, StringComparison.OrdinalIgnoreCase))
        {
            _lastBandA = currentBandA;
            if (_settings.BandAntRulesA.TryGetValue(currentBandA, out string? targetAntA) && targetAntA is "1" or "2")
                await ApplyAutoAntennaForPortAsync("A", currentBandA, targetAntA);
        }

        string currentBandB = ResolveTgxlBandName(_tgxlState.GetValueOrDefault("bandB", "0"), _tgxlState.GetValueOrDefault("freqB", "0.000"));
        if (!string.IsNullOrEmpty(currentBandB) && !currentBandB.Equals(_lastBandB, StringComparison.OrdinalIgnoreCase))
        {
            _lastBandB = currentBandB;
            if (_settings.BandAntRulesB.TryGetValue(currentBandB, out string? targetAntB) && targetAntB is "1" or "2")
                await ApplyAutoAntennaForPortAsync("B", currentBandB, targetAntB);
        }
    }

    private void RefreshAllTgxlPorts()
    {
        UpdateSingleTgxlPort("A", _tgxlModeA, _tgxlAntA, _relaysA, _tgxlBandPillsA, TgxlModeTextA, TgxlOperBtnA, TgxlStbyBtnA, TgxlBypBtnA, TgxlAnt1BtnA, TgxlAnt2BtnA, TgxlSwrTextA, TgxlSwrLedA, TgxlFreqTextA, TgxlRelaysTextA, RecallPresetBtnA);
        UpdateSingleTgxlPort("B", _tgxlModeB, _tgxlAntB, _relaysB, _tgxlBandPillsB, TgxlModeTextB, TgxlOperBtnB, TgxlStbyBtnB, TgxlBypBtnB, TgxlAnt1BtnB, TgxlAnt2BtnB, TgxlSwrTextB, TgxlSwrLedB, TgxlFreqTextB, TgxlRelaysTextB, RecallPresetBtnB);
    }

    private void UpdateSingleTgxlPort(
        string p, string mode, string ant, (string c1, string l, string c2) relays,
        Dictionary<string, Border> bandPills, TextBlock modeText,
        Button operBtn, Button stbyBtn, Button bypBtn, Button ant1Btn, Button ant2Btn,
        TextBlock swrText, LedBarGraph swrLed, TextBlock freqText, TextBlock relaysText, Button recallBtn)
    {
        string rawBand = _tgxlState.GetValueOrDefault($"band{p}", "0");
        string freq    = _tgxlState.GetValueOrDefault($"freq{p}", "0.000");
        string swrStr  = _tgxlState.GetValueOrDefault("swr", "-60.0");

        string resolvedBand = ResolveTgxlBandName(rawBand, freq);
        string displayBand = string.IsNullOrEmpty(resolvedBand) ? "---" : resolvedBand;

        UpdateBandGridHighlight(bandPills, resolvedBand, BandAmberBg, BandAmberBorder, portRuleOwner: p);

        modeText.Text = mode switch { "OPER" => "OPERATE", "STBY" => "STANDBY", "BYP" => "BYPASS", _ => "---" };

        double swrVal = 1.0;
        string swrDisplay = "1.00 : 1";
        if (double.TryParse(swrStr, out double parsedSwr) && parsedSwr >= 1.0)
        {
            swrVal = parsedSwr;
            swrDisplay = $"{swrVal:F2} : 1";
        }

        freqText.Text = $"{displayBand} ({freq} kHz)";
        swrText.Text = swrDisplay;
        relaysText.Text = $"{relays.c1} / {relays.l} / {relays.c2}";
        swrLed.Value = swrVal;

        var presetDict = p == "A" ? _settings.RelayPresetsA : _settings.RelayPresetsB;
        string presetKey = $"{resolvedBand}|{ant}";
        if (!string.IsNullOrEmpty(resolvedBand) && presetDict.TryGetValue(presetKey, out var saved))
        {
            recallBtn.Content = $"RECALL ({saved.C1}/{saved.L}/{saved.C2})";
            recallBtn.IsEnabled = true;
        }
        else
        {
            recallBtn.Content = "RECALL (NONE)";
            recallBtn.IsEnabled = false;
        }

        SetButtonLit(operBtn, mode == "OPER", OperBg, OperBorder);
        SetButtonLit(stbyBtn, mode == "STBY", StbyBg, StbyBorder);
        SetButtonLit(bypBtn,  mode == "BYP",  BypBg,  BypBorder);
        SetButtonLit(ant1Btn, ant == "1", AntBg, AntBorder);
        SetButtonLit(ant2Btn, ant == "2", AntBg, AntBorder);
    }
}
