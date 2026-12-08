using System.Windows;
using System.Windows.Threading;
using BrightnessTray.Core;
using BrightnessTray.Ddc;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace BrightnessTray.App;

/// <summary>Owns the tray icon, the flyout and the current set of monitors.</summary>
internal sealed class TrayController : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Forms.ToolStripMenuItem _startupItem;
    private readonly FlyoutWindow _window = new();
    private readonly DispatcherTimer _rescanDebounce;

    private BrightnessPanel? _panel;
    private int _scanGeneration;

    public TrayController(bool showOnStart)
    {
        _startupItem = new Forms.ToolStripMenuItem("Start with Windows") { Checked = StartupRegistration.IsEnabled };
        _startupItem.Click += (_, _) =>
        {
            StartupRegistration.IsEnabled = !StartupRegistration.IsEnabled;
            _startupItem.Checked = StartupRegistration.IsEnabled;
        };

        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Rescan monitors", null, (_, _) => _ = RescanAsync());
        menu.Items.Add(_startupItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => Application.Current.Shutdown());

        _icon = new Forms.NotifyIcon
        {
            Icon = TrayIcon.Create(),
            Text = "Brightness",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) ToggleFlyout();
        };

        _window.RescanRequested += (_, _) => _ = RescanAsync();

        // Display events arrive in bursts; wait for them to settle before touching DDC.
        _rescanDebounce = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        _rescanDebounce.Tick += (_, _) =>
        {
            _rescanDebounce.Stop();
            _ = RescanAsync();
        };

        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        _ = RescanAsync();

        if (showOnStart)
        {
            _window.Pinned = true;
            _window.ShowFlyout();
        }
    }

    private void ToggleFlyout()
    {
        if (_window.IsVisible)
        {
            _window.Pinned = false;
            _window.HideFlyout();
            return;
        }
        if (_window.JustHidden) return;

        _window.ShowFlyout();

        // The monitor's own buttons may have changed things since the flyout was last open.
        if (_panel is { } panel) Task.Run(panel.Refresh);
    }

    /// <summary>Throws away the current monitor handles and finds the working monitors again.</summary>
    private async Task RescanAsync()
    {
        var generation = ++_scanGeneration;
        _window.Scanning = _panel is null;

        // Physical monitor handles go stale when the display topology changes, so the old
        // panel is always replaced rather than patched.
        var old = _panel;
        var panel = await Task.Run(() =>
        {
            old?.Dispose();
            var fresh = new BrightnessPanel(MonitorDiscovery.Discover());
            fresh.Refresh();
            return fresh;
        });

        if (generation != _scanGeneration)
        {
            // A newer scan started meanwhile and will supply the panel.
            await Task.Run(panel.Dispose);
            return;
        }

        _panel = panel;
        _window.DataContext = panel;
        _window.Scanning = false;
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => QueueRescan();

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) QueueRescan();
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.General) return;
        _window.Dispatcher.BeginInvoke(() =>
        {
            var previous = _icon.Icon;
            _icon.Icon = TrayIcon.Create();
            previous?.Dispose();
        });
    }

    private void QueueRescan() => _window.Dispatcher.BeginInvoke(() =>
    {
        _rescanDebounce.Stop();
        _rescanDebounce.Start();
    });

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        _rescanDebounce.Stop();
        _scanGeneration++;
        _icon.Visible = false;
        _icon.Dispose();
        _window.CloseForExit();
        _panel?.Dispose();
    }
}
