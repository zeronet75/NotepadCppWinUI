using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace NotepadCppWinUI;

public sealed partial class SettingsWindow : Window
{
    private const int GWL_HWNDPARENT = -8;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    private readonly TaskCompletionSource<bool> _tcs = new();
    private bool _saved;
    private bool _micaApplied;
    private bool _closed;
    private DispatcherTimer? _refocus;

    public ElementTheme Theme { get; private set; }
    public bool Wrap { get; private set; }
    public bool Spell { get; private set; }
    public bool AutoCorrect { get; private set; }
    public bool ShowStatus { get; private set; }
    public bool Session { get; private set; }
    public string Endpoint { get; private set; } = "";
    public string Model { get; private set; } = "";

    public SettingsWindow(ElementTheme theme, bool wrap, bool spell, bool autoCorrect,
        bool showStatus, bool sessionRestore, string endpoint, string model, IntPtr ownerHwnd)
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDrag);

        Theme = theme;
        Wrap = wrap;
        Spell = spell;
        AutoCorrect = autoCorrect;
        ShowStatus = showStatus;
        Session = sessionRestore;
        Endpoint = endpoint;
        Model = model;

        SettingsRoot.RequestedTheme = theme;
        ThemeCombo.SelectedIndex = theme switch { ElementTheme.Light => 0, ElementTheme.Dark => 1, _ => 2 };
        WrapSwitch.IsOn = wrap;
        SpellSwitch.IsOn = spell;
        AutoCorrectSwitch.IsOn = autoCorrect;
        StatusSwitch.IsOn = showStatus;
        SessionSwitch.IsOn = sessionRestore;
        EndpointBox.Text = endpoint;
        ModelBox.Text = model;

        try
        {
            SetWindowLongPtr(WinRT.Interop.WindowNative.GetWindowHandle(this), GWL_HWNDPARENT, ownerHwnd);
            AppWindow.Resize(new SizeInt32(560, 780));
            var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest);
            int x = area.WorkArea.X + (area.WorkArea.Width - 560) / 2;
            int y = area.WorkArea.Y + (area.WorkArea.Height - 780) / 2;
            AppWindow.Move(new PointInt32(x, y));
        }
        catch { }

        ApplyTitleBarTheme();

        SaveButton.Click += (_, _) => ReadValuesAndClose(true);
        CancelButton.Click += (_, _) => ReadValuesAndClose(false);
        Closed += (_, _) =>
        {
            _closed = true;
            _refocus?.Stop();
            _tcs.TrySetResult(_saved);
        };
        SettingsRoot.Loaded += (_, _) =>
        {
            try { AppWindow.MoveInZOrderAtTop(); } catch { }
            Activate();
        };
        Activated += (_, args) =>
        {
            if (_micaApplied || args.WindowActivationState == WindowActivationState.Deactivated) return;
            _micaApplied = true;
            SystemBackdrop = new MicaBackdrop();
        };

        Activate();
        // Reafirmar la activación cuando el clic/menú de origen ya terminó,
        // para que la ventana principal no recupere el foco por detrás.
        _refocus = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
        _refocus.Tick += (_, _) =>
        {
            _refocus?.Stop();
            if (_closed) return;
            try { AppWindow.MoveInZOrderAtTop(); } catch { }
            try { Activate(); } catch { }
        };
        _refocus.Start();
    }

    public Task<bool> ShowAsync() => _tcs.Task;

    private void ReadValuesAndClose(bool save)
    {
        if (save)
        {
            Theme = ThemeCombo.SelectedIndex switch
            {
                0 => ElementTheme.Light,
                1 => ElementTheme.Dark,
                _ => ElementTheme.Default,
            };
            Wrap = WrapSwitch.IsOn;
            Spell = SpellSwitch.IsOn;
            AutoCorrect = AutoCorrectSwitch.IsOn;
            ShowStatus = StatusSwitch.IsOn;
            Session = SessionSwitch.IsOn;
            Endpoint = string.IsNullOrWhiteSpace(EndpointBox.Text) ? "http://localhost:1234" : EndpointBox.Text.Trim();
            Model = string.IsNullOrWhiteSpace(ModelBox.Text) ? "local-model" : ModelBox.Text.Trim();
            _saved = true;
        }
        Close();
    }

    private void ApplyTitleBarTheme()
    {
        bool dark = Theme switch
        {
            ElementTheme.Dark => true,
            ElementTheme.Light => false,
            _ => Application.Current.RequestedTheme == ApplicationTheme.Dark,
        };
        try
        {
            IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            int flag = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref flag, sizeof(int));
        }
        catch { }
        try
        {
            var tb = AppWindow.TitleBar;
            var fg = dark ? Windows.UI.Color.FromArgb(255, 255, 255, 255)
                          : Windows.UI.Color.FromArgb(255, 26, 26, 26);
            var transparent = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            tb.ButtonForegroundColor = fg;
            tb.ButtonBackgroundColor = transparent;
            tb.ButtonHoverForegroundColor = fg;
            tb.ButtonHoverBackgroundColor = dark
                ? Windows.UI.Color.FromArgb(40, 255, 255, 255)
                : Windows.UI.Color.FromArgb(28, 0, 0, 0);
            tb.ButtonPressedForegroundColor = fg;
            tb.ButtonPressedBackgroundColor = dark
                ? Windows.UI.Color.FromArgb(72, 255, 255, 255)
                : Windows.UI.Color.FromArgb(48, 0, 0, 0);
            tb.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(150, fg.R, fg.G, fg.B);
            tb.ButtonInactiveBackgroundColor = transparent;
        }
        catch { }
    }
}
