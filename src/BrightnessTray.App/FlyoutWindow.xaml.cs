using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;

namespace BrightnessTray.App;

public partial class FlyoutWindow : Window
{
    private const int WheelStep = 5;
    private const int EdgeGap = 12;

    private DateTime _hiddenAt = DateTime.MinValue;
    private bool _exiting;

    public FlyoutWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => ApplyWindowStyle();
        SizeChanged += (_, _) => MoveAboveTray();
        Deactivated += (_, _) => HideFlyout();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) HideFlyout();
        };
    }

    public event EventHandler? RescanRequested;

    /// <summary>When set, the flyout stays open after losing focus. Used by --show.</summary>
    public bool Pinned { get; set; }

    public bool Scanning
    {
        set => ScanningText.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// True if the flyout closed a moment ago. Clicking the tray icon while the flyout is open
    /// first takes focus away (closing it), so that click must not reopen it.
    /// </summary>
    public bool JustHidden => DateTime.UtcNow - _hiddenAt < TimeSpan.FromMilliseconds(300);

    public void ShowFlyout()
    {
        Show();
        MoveAboveTray();
        Activate();
        SetForegroundWindow(new WindowInteropHelper(this).Handle);
    }

    public void HideFlyout()
    {
        if (!IsVisible || Pinned) return;
        _hiddenAt = DateTime.UtcNow;
        Hide();
    }

    public void CloseForExit()
    {
        _exiting = true;
        Close();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        // Alt+F4 hides rather than destroys; the window is reused for the life of the app.
        if (!_exiting)
        {
            e.Cancel = true;
            HideFlyout();
        }
        base.OnClosing(e);
    }

    private void MoveAboveTray()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - EdgeGap;
        Top = area.Bottom - ActualHeight - EdgeGap;
    }

    private void Slider_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        var slider = (Slider)sender;
        slider.Value += e.Delta > 0 ? WheelStep : -WheelStep;
        e.Handled = true;
    }

    private void Rescan_Click(object sender, RoutedEventArgs e) => RescanRequested?.Invoke(this, EventArgs.Empty);

    private void ApplyWindowStyle()
    {
        var handle = new WindowInteropHelper(this).Handle;

        // Windows 11 rounded corners.
        var round = DwmwcpRound;
        _ = DwmSetWindowAttribute(handle, DwmwaWindowCornerPreference, ref round, sizeof(int));

        // Keep the flyout out of Alt+Tab.
        var style = GetWindowLongPtr(handle, GwlExStyle).ToInt64();
        SetWindowLongPtr(handle, GwlExStyle, new IntPtr(style | WsExToolWindow));
    }

    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x80;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}
