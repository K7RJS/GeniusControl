using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Threading;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingColor = System.Drawing.Color;
using DrawingGraphics = System.Drawing.Graphics;
using DrawingIcon = System.Drawing.Icon;
using DrawingPen = System.Drawing.Pen;
using DrawingSolidBrush = System.Drawing.SolidBrush;
using WinForms = System.Windows.Forms;

namespace GeniusControl;

public sealed class TrayAndIdleManager : IDisposable
{
    private readonly Window _owner;
    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly DispatcherTimer _idleTimer;

    private DateTime _lastActivityUtc = DateTime.UtcNow;
    private int _timeoutMinutes;
    private bool _isPgxlConnected;
    private bool? _isPgxlOperate;
    private DrawingIcon? _currentIcon;

    public event Action? RequestShowWindow;
    public event Action? RequestPgxlOperate;
    public event Action? RequestPgxlStandby;
    public event Action? RequestExitApp;
    public event Action<string>? LogMessage;

    public TrayAndIdleManager(Window owner, int initialTimeoutMinutes)
    {
        _owner = owner;
        _timeoutMinutes = Math.Max(0, initialTimeoutMinutes);

        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Open Genius Control", null, (_, _) => RequestShowWindow?.Invoke());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("PGXL -> OPERATE", null, (_, _) => RequestPgxlOperate?.Invoke());
        menu.Items.Add("PGXL -> STANDBY", null, (_, _) => RequestPgxlStandby?.Invoke());
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => RequestExitApp?.Invoke());

        _currentIcon = BuildStatusIcon(DrawingColor.FromArgb(180, 50, 50));

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _currentIcon,
            Text = "Genius Control — Disconnected",
            Visible = true,
            ContextMenuStrip = menu
        };

        _notifyIcon.DoubleClick += (_, _) => RequestShowWindow?.Invoke();

        _idleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _idleTimer.Tick += IdleTimer_Tick;
        _idleTimer.Start();
    }

    public void SetTimeoutMinutes(int minutes)
    {
        _timeoutMinutes = Math.Max(0, minutes);
        RecordActivity();
    }

    public void RecordActivity()
    {
        _lastActivityUtc = DateTime.UtcNow;
    }

    public void UpdateAmplifierStatus(bool connected, bool? isOperate, string stateLabel)
    {
        if (_isPgxlConnected == connected && _isPgxlOperate == isOperate) return;

        _isPgxlConnected = connected;
        _isPgxlOperate = isOperate;

        if (isOperate == true)
            RecordActivity();

        DrawingColor badgeColor = !connected
            ? DrawingColor.FromArgb(180, 50, 50)
            : (isOperate == true ? DrawingColor.FromArgb(24, 185, 68) : DrawingColor.FromArgb(217, 145, 16));

        var oldIcon = _currentIcon;
        _currentIcon = BuildStatusIcon(badgeColor);
        _notifyIcon.Icon = _currentIcon;
        oldIcon?.Dispose();

        string tip = !connected
            ? "Genius Control — PGXL Disconnected"
            : $"Genius Control — PGXL {stateLabel}";
        _notifyIcon.Text = tip.Length > 63 ? tip[..63] : tip;
    }

    public void MinimizeToTray()
    {
        _owner.Hide();
        _notifyIcon.ShowBalloonTip(
            1800,
            "Genius Control Minimized",
            "Running in the system tray. Double-click the icon to restore.",
            WinForms.ToolTipIcon.Info);
    }

    public void RestoreFromTray()
    {
        _owner.Show();
        if (_owner.WindowState == WindowState.Minimized)
            _owner.WindowState = WindowState.Normal;
        _owner.Activate();
    }

    private void IdleTimer_Tick(object? sender, EventArgs e)
    {
        if (_timeoutMinutes <= 0) return;
        if (!_isPgxlConnected || _isPgxlOperate != true) return;

        double idleMinutes = (DateTime.UtcNow - _lastActivityUtc).TotalMinutes;
        if (idleMinutes >= _timeoutMinutes)
        {
            RecordActivity();
            LogMessage?.Invoke($"[Auto-Standby] No TX/RF activity for {_timeoutMinutes} min -> switching PGXL to STANDBY.");
            RequestPgxlStandby?.Invoke();
        }
    }

    private static DrawingIcon BuildStatusIcon(DrawingColor fill)
    {
        using var bmp = new DrawingBitmap(16, 16);
        using (var g = DrawingGraphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(DrawingColor.Transparent);

            using var bgBrush = new DrawingSolidBrush(DrawingColor.FromArgb(30, 30, 34));
            g.FillEllipse(bgBrush, 0, 0, 15, 15);

            using var statusBrush = new DrawingSolidBrush(fill);
            g.FillEllipse(statusBrush, 2, 2, 11, 11);

            using var pen = new DrawingPen(DrawingColor.White, 1.2f);
            g.DrawEllipse(pen, 2, 2, 11, 11);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var temp = DrawingIcon.FromHandle(hIcon);
            return (DrawingIcon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public void Dispose()
    {
        _idleTimer.Stop();
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _currentIcon?.Dispose();
    }
}
