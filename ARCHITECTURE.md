
1. Project Overview & Runtime Stack

• Target Framework: .NET 11.0 (net11.0-windows) desktop application built with WPF (<UseWPF>true</UseWPF>) and Windows Forms (<UseWindowsForms>true</UseWindowsForms>, used strictly for the system tray NotifyIcon).
• Deployment Model: Self-contained, single-file win-x64 executable (GeniusControl.exe).
• Hardware Controlled:
	• FLEX-6600 Transceiver — SmartSDR TCP API on port 4992 + UDP discovery 4992.
	• 4O3A / Flex Power Genius XL (PGXL) — TCP control/status protocol on port 9008 + UDP discovery 9008–9011.
	• 4O3A / Flex Tuner Genius XL SO2R (TGXL) — TCP control/status protocol on port 9010 + UDP discovery 9008–9011.

2. Project File Map


File	Role & Key Responsibilities
GeniusControl.csproj
	Configures WinExe output for net11.0-windows, enables WPF + WinForms, and sets <ImplicitUsings>disable</ImplicitUsings> to avoid namespace collisions.
GlobalUsings.cs
	Explicitly aliases Application, UserControl, Button, Color, and Brushes to System.Windows.* so both the main assembly and WPF _wpftmp build resolve types cleanly.
App.xaml & App.xaml.cs
	Application entry point and global dark-theme styles for Button, TextBox, CheckBox, and ComboBox.
GeniusClient.cs
	Asynchronous TCP line-protocol client used for PGXL (9008) and TGXL (9010). Handles connection lifecycle, sequence-numbered commands (`C
FlexRadioClient.cs
	Asynchronous TCP client for the FLEX-6600 (4992). Subscribes to sub slice all and sub tx all, tracks all active slices (A, B, C, D), monitors TX/RX interlock state, and enforces RF drive limits (transmit set rfpower=<W>).
DeviceDiscoveryAndSettings.cs
	Defines AppSettings, RelayPreset, SettingsManager (JSON persistence in %LocalAppData%\GeniusControl\settings.json), and GeniusLanScanner (parallel UDP beacon listener + /24 subnet TCP port probe for ports 4992, 9008, and 9010).
TrayAndIdleManager.cs
	Manages the Windows notification tray NotifyIcon (with dynamically generated green/amber/red status icon and context menu) and the Auto-Standby Idle Timer that drops PGXL to Standby after TX/RF inactivity.
LedBarGraph.xaml & LedBarGraph.xaml.cs
	Custom segmented LED bar graph control (Minimum, Maximum, Value, SegmentCount, WarnRatio, DangerRatio) with a white decaying peak-hold LED marker (~1.4 s hold).
MainWindow.xaml
	Main UI layout: draggable top bar (FLEX/PGXL/TGXL connections, SCAN, SAFE TUNE A/B, PIN, TRAY, MINI, HIDE LOG), FLEX multi-slice & drive limiter strip, safety alert banner, side-by-side PGXL & TGXL SO2R cards, and collapsible diagnostic log.
MainWindow.xaml.cs
	Partial class handling window initialization, settings load/save, window position restoration, PIN (Always-on-Top), TRAY minimize, MINI view layout toggle, connection lifecycle, and LAN scan trigger.
MainWindow.FlexAndHelpers.cs
	Partial class handling dynamic FLEX slice chip rendering (A–D), auto-reconnect watchdog, safety alerts (faults, SWR > 2.2, Temp >= 55°C), Smart Safe-Tune state machine, per-band auto-antenna switching, right-click antenna renaming, and C1/L/C2 relay preset save/recall.


3. Key Automation & Safety State Machines

• Smart Safe-Tune (SAFE TUNE A / SAFE TUNE B):
	1. Records whether PGXL is currently in OPERATE.
	2. Sends operate set=0 to place PGXL into STANDBY.
	3. Activates TGXL channel (ch=1 for Port A, ch=2 for Port B), clears bypass, and sends autotune.
	4. Polls TGXL status every 250 ms until tuning=1 transitions back to tuning=0 (with a 15-second timeout).
	5. Enforces the FLEX-6600 TX drive cap and restores PGXL to OPERATE if it was originally operating.
• Automatic TX Drive Limiter:
	• Whenever PGXL enters OPERATE (or when rfpower increases while PGXL is operating), FlexRadioClient.EnforceDriveLimitAsync caps the FLEX-6600's rfpower to MaxAmpDriveWatts (default 50 W).
• Per-Band Antenna Auto-Switching:
	• Clicking any band pill (160m–6m) on TGXL Port A or Port B cycles None → ANT 1 → ANT 2. When a band change is detected on either port, the app automatically sends activate ch=<1|2> and activate ant=<1|2>.
• Auto-Reconnect Watchdog & Auto-Standby Idle Timer:
	• A 4-second watchdog automatically reconnects any device (FLEX, PGXL, TGXL) that drops offline unless manually disconnected.
	• A 10-second idle timer resets whenever TX interlock is active or forward power exceeds 5 W, automatically switching PGXL to STANDBY if idle time exceeds AutoStandbyMinutes.

4. Persisted Configuration (settings.json)

Stored at %LocalAppData%\GeniusControl\settings.json:
• Network & Startup: FlexIp, PgxlIp, TgxlIp, AutoConnectOnStartup.
• Window & UI State: WindowLeft, WindowTop, IsLogVisible, IsMiniView, AlwaysOnTop.
• Protection & Automation: AutoLimitDrive, MaxAmpDriveWatts, AutoStandbyMinutes.
• Antenna & Tuner Customizations: Ant1NameA, Ant2NameA, Ant1NameB, Ant2NameB, BandAntRulesA, BandAntRulesB, RelayPresetsA, RelayPresetsB.
