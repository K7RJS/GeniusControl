using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace GeniusControl;

public partial class MainWindow : Window
{
    private readonly FlexRadioClient _flex = new();
    private readonly GeniusClient _pgxl = new("PGXL", 9008);
    private readonly GeniusClient _tgxl = new("TGXL", 9010);
    private readonly DispatcherTimer _pollTimer;
    private readonly DispatcherTimer _watchdogTimer;
    private readonly TrayAndIdleManager _trayAndIdle;
    private AppSettings _settings = new();

    private readonly Dictionary<string, string> _pgxlState = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _tgxlState = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, Border> _pgxlBandPillsA = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Border> _pgxlBandPillsB = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Border> _tgxlBandPillsA = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Border> _tgxlBandPillsB = new(StringComparer.OrdinalIgnoreCase);

    private static readonly string[] AmateurBands =
        ["160m", "80m", "60m", "40m", "30m", "20m", "17m", "15m", "12m", "10m", "6m"];

    private bool? _pgxlOperateActive = null;
    private string _tgxlModeA = "NONE";
    private string _tgxlModeB = "NONE";
    private string _tgxlAntA = "NONE";
    private string _tgxlAntB = "NONE";

    private string _lastBandA = string.Empty;
    private string _lastBandB = string.Empty;
    private bool _safeTuneInProgress;

    private (string c1, string l, string c2) _relaysA = ("0", "0", "0");
    private (string c1, string l, string c2) _relaysB = ("0", "0", "0");

    private bool _flexWantConnected;
    private bool _pgxlWantConnected;
    private bool _tgxlWantConnected;
    private bool _flexReconnecting;
    private bool _pgxlReconnecting;
    private bool _tgxlReconnecting;

    private DateTime _lastBeepUtc = DateTime.MinValue;
    private bool _alertDismissed;
    private bool _isLogVisible = true;
    private bool _isMiniView = false;
    private bool _isAlwaysOnTop = false;
    private bool _isInitializing = true;

    private static readonly SolidColorBrush NormalCardBorder   = new(Color.FromRgb(63, 63, 70));
    private static readonly SolidColorBrush AlertCardBorder    = new(Color.FromRgb(255, 68, 68));
    private static readonly SolidColorBrush SafeTuneIdleBg     = new(Color.FromRgb(0, 90, 158));
    private static readonly SolidColorBrush SafeTuneIdleBorder = new(Color.FromRgb(56, 151, 232));
    private static readonly SolidColorBrush SafeTuneBusyBg     = new(Color.FromRgb(196, 128, 12));
    private static readonly SolidColorBrush SafeTuneBusyBorder = new(Color.FromRgb(255, 204, 64));

    private static readonly SolidColorBrush DimBg      = new(Color.FromRgb(45, 45, 48));
    private static readonly SolidColorBrush DimBorder  = new(Color.FromRgb(70, 70, 74));
    private static readonly SolidColorBrush DimText    = new(Color.FromRgb(185, 185, 190));
    private static readonly SolidColorBrush OperBg     = new(Color.FromRgb(22, 163, 58));
    private static readonly SolidColorBrush OperBorder = new(Color.FromRgb(74, 235, 114));
    private static readonly SolidColorBrush StbyBg     = new(Color.FromRgb(196, 128, 12));
    private static readonly SolidColorBrush StbyBorder = new(Color.FromRgb(255, 204, 64));
    private static readonly SolidColorBrush BypBg      = new(Color.FromRgb(194, 65, 24));
    private static readonly SolidColorBrush BypBorder  = new(Color.FromRgb(255, 128, 82));
    private static readonly SolidColorBrush AntBg      = new(Color.FromRgb(14, 116, 178));
    private static readonly SolidColorBrush AntBorder  = new(Color.FromRgb(76, 194, 255));

    private static readonly SolidColorBrush BandDimBg     = new(Color.FromRgb(30, 30, 33));
    private static readonly SolidColorBrush BandDimBorder = new(Color.FromRgb(54, 54, 58));
    private static readonly SolidColorBrush BandDimText   = new(Color.FromRgb(130, 130, 138));
    private static readonly SolidColorBrush BandAmberBg     = new(Color.FromRgb(217, 138, 14));
    private static readonly SolidColorBrush BandAmberBorder = new(Color.FromRgb(255, 212, 82));
    private static readonly SolidColorBrush BandCyanBg      = new(Color.FromRgb(14, 116, 178));
    private static readonly SolidColorBrush BandCyanBorder  = new(Color.FromRgb(76, 194, 255));

    public MainWindow()
    {
        InitializeComponent();
        _settings = SettingsManager.Load();
        _settings.BandAntRulesA = new Dictionary<string, string>(_settings.BandAntRulesA ?? [], StringComparer.OrdinalIgnoreCase);
        _settings.BandAntRulesB = new Dictionary<string, string>(_settings.BandAntRulesB ?? [], StringComparer.OrdinalIgnoreCase);
        _settings.RelayPresetsA = new Dictionary<string, RelayPreset>(_settings.RelayPresetsA ?? [], StringComparer.OrdinalIgnoreCase);
        _settings.RelayPresetsB = new Dictionary<string, RelayPreset>(_settings.RelayPresetsB ?? [], StringComparer.OrdinalIgnoreCase);

        _trayAndIdle = new TrayAndIdleManager(this, _settings.AutoStandbyMinutes);
        _trayAndIdle.RequestShowWindow += () => Dispatcher.Invoke(_trayAndIdle.RestoreFromTray);
        _trayAndIdle.RequestPgxlOperate += () => Dispatcher.Invoke(() => PgxlOperate_Click(this, new RoutedEventArgs()));
        _trayAndIdle.RequestPgxlStandby += () => Dispatcher.Invoke(() => PgxlStandby_Click(this, new RoutedEventArgs()));
        _trayAndIdle.RequestExitApp += () => Dispatcher.Invoke(Close);
        _trayAndIdle.LogMessage += AppendLog;

        BuildBandGrids();
        RenderFlexSlices([]);
        WireEvents();

        _isLogVisible = _settings.IsLogVisible;
        _isMiniView = _settings.IsMiniView;
        _isAlwaysOnTop = _settings.AlwaysOnTop;

        FlexIpBox.Text = _settings.FlexIp;
        PgxlIpBox.Text = _settings.PgxlIp;
        TgxlIpBox.Text = _settings.TgxlIp;
        AutoConnectChk.IsChecked = _settings.AutoConnectOnStartup;
        AutoDriveLimitChk.IsChecked = _settings.AutoLimitDrive;
        MaxDriveBox.Text = Math.Clamp(_settings.MaxAmpDriveWatts, 1, 100).ToString();

        SelectAutoStandbyItem(_settings.AutoStandbyMinutes);
        ApplyAlwaysOnTop();
        RestoreWindowPosition();
        ApplyAntennaLabelsFromSettings();
        ApplyViewLayout(adjustWindowSize: false);

        RefreshPgxlButtons();
        RefreshAllTgxlPorts();

        _isInitializing = false;

        _pollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(2500) };
        _pollTimer.Tick += async (_, _) =>
        {
            if (_safeTuneInProgress) return;
            if (_pgxl.IsConnected) await _pgxl.SendCommandAsync("status");
            if (_tgxl.IsConnected) await _tgxl.SendCommandAsync("status");
        };
        _pollTimer.Start();

        _watchdogTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _watchdogTimer.Tick += WatchdogTimer_Tick;
        _watchdogTimer.Start();

        Loaded += MainWindow_Loaded;
    }

    private void SelectAutoStandbyItem(int minutes)
    {
        foreach (ComboBoxItem item in AutoStandbyCombo.Items)
        {
            if (item.Tag is string tag && int.TryParse(tag, out int val) && val == minutes)
            {
                AutoStandbyCombo.SelectedItem = item;
                return;
            }
        }
        AutoStandbyCombo.SelectedIndex = 2; // Default 30m
    }

    private void AutoStandbyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AutoStandbyCombo.SelectedItem is ComboBoxItem item &&
            item.Tag is string tag &&
            int.TryParse(tag, out int mins))
        {
            _settings.AutoStandbyMinutes = mins;
            _trayAndIdle.SetTimeoutMinutes(mins);
            SaveCurrentSettings();
        }
    }

    private void PinTopBtn_Click(object sender, RoutedEventArgs e)
    {
        _isAlwaysOnTop = !_isAlwaysOnTop;
        ApplyAlwaysOnTop();
        SaveCurrentSettings();
    }

    private void ApplyAlwaysOnTop()
    {
        Topmost = _isAlwaysOnTop;
        SetButtonLit(PinTopBtn, _isAlwaysOnTop, AntBg, AntBorder);
        PinTopBtn.Content = _isAlwaysOnTop ? "PINNED" : "PIN";
    }

    private void TrayBtn_Click(object sender, RoutedEventArgs e)
    {
        SaveCurrentSettings();
        _trayAndIdle.MinimizeToTray();
    }

    private void TopBar_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left && e.ButtonState == MouseButtonState.Pressed)
        {
            try { DragMove(); } catch { }
        }
    }

    private void RestoreWindowPosition()
    {
        if (_settings.WindowLeft is double left && _settings.WindowTop is double top)
        {
            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vRight = vLeft + SystemParameters.VirtualScreenWidth;
            double vBottom = vTop + SystemParameters.VirtualScreenHeight;

            if (left >= vLeft - 50 && left <= vRight - 150 &&
                top >= vTop && top <= vBottom - 120)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = left;
                Top = top;
            }
        }
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyViewLayout(adjustWindowSize: true);
        if (_settings.AutoConnectOnStartup) await ConnectAllAsync();
    }

    private void SaveCurrentSettings()
    {
        if (_isInitializing) return;

        _settings.FlexIp = FlexIpBox.Text.Trim();
        _settings.PgxlIp = PgxlIpBox.Text.Trim();
        _settings.TgxlIp = TgxlIpBox.Text.Trim();
        _settings.AutoConnectOnStartup = AutoConnectChk.IsChecked == true;
        _settings.AutoLimitDrive = AutoDriveLimitChk.IsChecked == true;
        if (int.TryParse(MaxDriveBox.Text, out int cap)) _settings.MaxAmpDriveWatts = Math.Clamp(cap, 1, 100);
        _settings.IsLogVisible = _isLogVisible;
        _settings.IsMiniView = _isMiniView;
        _settings.AlwaysOnTop = _isAlwaysOnTop;
        _settings.Ant1NameA = TgxlAnt1BtnA.Content?.ToString() ?? "ANT 1";
        _settings.Ant2NameA = TgxlAnt2BtnA.Content?.ToString() ?? "ANT 2";
        _settings.Ant1NameB = TgxlAnt1BtnB.Content?.ToString() ?? "ANT 1";
        _settings.Ant2NameB = TgxlAnt2BtnB.Content?.ToString() ?? "ANT 2";
        _settings.WindowLeft = Left;
        _settings.WindowTop = Top;
        SettingsManager.Save(_settings);
    }

    private void AutoConnectChk_Changed(object sender, RoutedEventArgs e) => SaveCurrentSettings();

    private void ToggleMiniBtn_Click(object sender, RoutedEventArgs e)
    {
        _isMiniView = !_isMiniView;
        ApplyViewLayout(adjustWindowSize: true);
        SaveCurrentSettings();
    }

    private void ToggleLogBtn_Click(object sender, RoutedEventArgs e)
    {
        _isLogVisible = !_isLogVisible;
        ApplyViewLayout(adjustWindowSize: true);
        SaveCurrentSettings();
    }

    private void ApplyViewLayout(bool adjustWindowSize)
    {
        if (_isMiniView)
        {
            FlexConnControls.Visibility = Visibility.Collapsed;
            PgxlConnControls.Visibility = Visibility.Collapsed;
            TgxlConnControls.Visibility = Visibility.Collapsed;
            DiscoveryControls.Visibility = Visibility.Collapsed;
            PgxlTelemetryPanel.Visibility = Visibility.Collapsed;
            TgxlManualRelaysA.Visibility = Visibility.Collapsed;
            TgxlManualRelaysB.Visibility = Visibility.Collapsed;
            ToggleLogBtn.Visibility = Visibility.Collapsed;

            LogPanel.Visibility = Visibility.Collapsed;
            LogRow.Height = new GridLength(0);

            ToggleMiniBtn.Content = "FULL";
            ToggleMiniBtn.Background = new SolidColorBrush(Color.FromRgb(14, 116, 178));
            ToggleMiniBtn.BorderBrush = new SolidColorBrush(Color.FromRgb(76, 194, 255));
            ToggleMiniBtn.Foreground = Brushes.White;

            if (adjustWindowSize) { Width = 1080; Height = 640; }
        }
        else
        {
            FlexConnControls.Visibility = Visibility.Visible;
            PgxlConnControls.Visibility = Visibility.Visible;
            TgxlConnControls.Visibility = Visibility.Visible;
            DiscoveryControls.Visibility = Visibility.Visible;
            PgxlTelemetryPanel.Visibility = Visibility.Visible;
            TgxlManualRelaysA.Visibility = Visibility.Visible;
            TgxlManualRelaysB.Visibility = Visibility.Visible;
            ToggleLogBtn.Visibility = Visibility.Visible;

            ToggleMiniBtn.Content = "MINI";
            ToggleMiniBtn.Background = DimBg;
            ToggleMiniBtn.BorderBrush = DimBorder;
            ToggleMiniBtn.Foreground = DimText;

            if (_isLogVisible)
            {
                LogPanel.Visibility = Visibility.Visible;
                LogRow.Height = new GridLength(135);
                ToggleLogBtn.Content = "HIDE LOG";
                if (adjustWindowSize) { Width = 1250; Height = 910; }
            }
            else
            {
                LogPanel.Visibility = Visibility.Collapsed;
                LogRow.Height = new GridLength(0);
                ToggleLogBtn.Content = "SHOW LOG";
                if (adjustWindowSize) { Width = 1250; Height = 765; }
            }
        }
    }

    private async Task ConnectAllAsync()
    {
        SaveCurrentSettings();
        var tasks = new List<Task>();

        if (!_flex.IsConnected && !string.IsNullOrWhiteSpace(FlexIpBox.Text))
        {
            _flexWantConnected = true;
            tasks.Add(Task.Run(async () =>
            {
                try { await _flex.ConnectAsync(FlexIpBox.Text.Trim()); }
                catch (Exception ex) { AppendLog($"FLEX Connect failed: {ex.Message}"); }
            }));
        }

        if (!_pgxl.IsConnected && !string.IsNullOrWhiteSpace(PgxlIpBox.Text))
        {
            _pgxlWantConnected = true;
            tasks.Add(Task.Run(async () =>
            {
                try { await Dispatcher.InvokeAsync(InitializePgxlSessionAsync).Task.Unwrap(); }
                catch (Exception ex) { AppendLog($"PGXL Connect failed: {ex.Message}"); }
            }));
        }

        if (!_tgxl.IsConnected && !string.IsNullOrWhiteSpace(TgxlIpBox.Text))
        {
            _tgxlWantConnected = true;
            tasks.Add(Task.Run(async () =>
            {
                try { await Dispatcher.InvokeAsync(InitializeTgxlSessionAsync).Task.Unwrap(); }
                catch (Exception ex) { AppendLog($"TGXL Connect failed: {ex.Message}"); }
            }));
        }

        await Task.WhenAll(tasks);
    }

    private async void FlexConnectBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_flex.IsConnected) { _flexWantConnected = false; _flex.Disconnect(); return; }
        SaveCurrentSettings();
        _flexWantConnected = true;
        try { await _flex.ConnectAsync(FlexIpBox.Text.Trim()); }
        catch (Exception ex) { AppendLog($"FLEX Connect failed: {ex.Message}"); }
    }

    private async void PgxlConnectBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_pgxl.IsConnected) { _pgxlWantConnected = false; _pgxl.Disconnect(); return; }
        SaveCurrentSettings();
        try { await InitializePgxlSessionAsync(); }
        catch (Exception ex) { AppendLog($"PGXL Connect failed: {ex.Message}"); }
    }

    private async void TgxlConnectBtn_Click(object sender, RoutedEventArgs e)
    {
        if (_tgxl.IsConnected) { _tgxlWantConnected = false; _tgxl.Disconnect(); return; }
        SaveCurrentSettings();
        try { await InitializeTgxlSessionAsync(); }
        catch (Exception ex) { AppendLog($"TGXL Connect failed: {ex.Message}"); }
    }

    private async Task InitializePgxlSessionAsync()
    {
        _pgxlWantConnected = true;
        await _pgxl.ConnectAsync(PgxlIpBox.Text.Trim());
        await Task.Delay(100);
        await _pgxl.SendCommandAsync("status");
    }

    private async Task InitializeTgxlSessionAsync()
    {
        _tgxlWantConnected = true;
        await _tgxl.ConnectAsync(TgxlIpBox.Text.Trim());
        await Task.Delay(100);
        await _tgxl.SendCommandAsync("status");
    }

    private async void ScanLanBtn_Click(object sender, RoutedEventArgs e)
    {
        ScanLanBtn.IsEnabled = false;
        ScanLanBtn.Content = "SCANNING...";
        AppendLog("Scanning LAN for FLEX, PGXL, and TGXL...");

        try
        {
            var (flexIp, pgxlIp, tgxlIp) = await GeniusLanScanner.DiscoverAsync(AppendLog);

            if (!string.IsNullOrEmpty(flexIp)) FlexIpBox.Text = flexIp;
            if (!string.IsNullOrEmpty(pgxlIp)) PgxlIpBox.Text = pgxlIp;
            if (!string.IsNullOrEmpty(tgxlIp)) TgxlIpBox.Text = tgxlIp;

            SaveCurrentSettings();

            if (flexIp == null && pgxlIp == null && tgxlIp == null)
                AppendLog("LAN Scan finished: no devices found.");
            else
                await ConnectAllAsync();
        }
        finally
        {
            ScanLanBtn.Content = "SCAN";
            ScanLanBtn.IsEnabled = true;
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        SaveCurrentSettings();
        _pollTimer.Stop();
        _watchdogTimer.Stop();
        _trayAndIdle.Dispose();
        _flex.Dispose();
        _pgxl.Dispose();
        _tgxl.Dispose();
        base.OnClosed(e);
    }
}
