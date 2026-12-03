using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Printing;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.Graphics.Printing;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using WinRT.Interop;

namespace NotepadCppWinUI;

public sealed partial class MainWindow : Window
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern uint GetPixel(IntPtr hdc, int x, int y);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    private sealed class DocumentTab
    {
        public StorageFile? File;
        public string? Path;
        public string Name = "Sin titulo";
        public bool Modified;
        public bool IsRtf;
        public double FontSize = 14;
        public string FontFamilyName = "Consolas";
        public Grid Host = null!;
        public RichEditBox Editor = null!;
        public TabViewItem Item = null!;
    }

    private sealed class SessionTab
    {
        public string? Path { get; set; }
        public string Text { get; set; } = "";
        public bool Modified { get; set; }
        public bool IsRtf { get; set; }
        public double FontSize { get; set; } = 14;
        public string FontFamilyName { get; set; } = "Consolas";
    }

    private sealed class SessionData
    {
        public List<SessionTab> Tabs { get; set; } = new();
        public int Selected { get; set; }
    }

    private readonly List<DocumentTab> _tabs = new();
    private DocumentTab? _active;
    private bool _loading;
    private bool _correcting;
    private bool _allowClose;
    private bool _wrap = true;
    private bool _spellCheck = true;
    private bool _autoCorrect;
    private bool _showStatus = true;
    private bool _sessionRestore = true;
    private bool _healing;
    private bool _backdropChecked;
    private int _backdropProbeMisses;
    private DispatcherTimer? _backdropWatch;
    private string _lastFind = "";
    private bool _lastMatchCase;
    private bool _lastWholeWord;
    private bool _settingsOpen;
    private bool _closing;
    private bool _dialogOpen;
    private bool _sessionDisabled;
    private readonly List<string> _recent = new();
    private readonly Dictionary<string, object> _settingsBaseline = new();
    private PrintDocument? _printDocument;
    private readonly List<UIElement> _printPages = new();
    private string _printText = "";
    private string _printFontFamily = "Consolas";
    private double _printFontSize = 11;
    private PrintManager? _printManager;
    private Windows.Graphics.Printing.IPrintDocumentSource? _printSource;
    private string _pageSizeName = "A4";
    private bool _pageLandscape;
    private double _pageMarginCm = 2.0;
    private string _lmEndpoint = "http://localhost:1234";
    private string _lmModel = "local-model";
    private ElementTheme _theme = ElementTheme.Default;
    private int _writingStart;
    private int _writingEnd;
    private DispatcherTimer? _autoTimer;
    private bool _micaApplied;

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TitleBarDrag);
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe)) AppWindow.SetIcon(exe);
        }
        catch { }
        _autoTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        _autoTimer.Tick += AutoTimer_Tick;

        LoadSettings();
        try
        {
            _sessionDisabled = Process.GetProcessesByName(Process.GetCurrentProcess().ProcessName).Length > 1;
        }
        catch { }
        RebuildRecentMenu();
        ApplyTheme();
        LoadSession();
        if (_tabs.Count == 0)
            AddTab(null, "", false, false);

        AppWindow.Resize(new SizeInt32(1120, 740));
        AppWindow.Closing += AppWindow_Closing;
        Closed += (_, _) => SaveSession();
        Activated += (_, args) =>
        {
            ApplyTitleBarTheme();
            if (args.WindowActivationState == WindowActivationState.Deactivated) return;
            if (!_micaApplied)
            {
                _micaApplied = true;
                SystemBackdrop = new MicaBackdrop();
            }
            StartBackdropWatch();
        };
        RegisterMultiAccelerators();
    }

    private void RegisterMultiAccelerators()
    {
        AddAccelerator(Windows.System.VirtualKey.N,
            Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Shift, AccelNewWindow);
        AddAccelerator(Windows.System.VirtualKey.S,
            Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Shift, AccelSaveAs);
        AddAccelerator(Windows.System.VirtualKey.S,
            Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Menu, AccelSaveAll);
        AddAccelerator(Windows.System.VirtualKey.W,
            Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Shift, AccelCloseWindow);
        AddAccelerator(Windows.System.VirtualKey.X,
            Windows.System.VirtualKeyModifiers.Control | Windows.System.VirtualKeyModifiers.Shift, AccelStrike);
    }

    private void AddAccelerator(Windows.System.VirtualKey key,
        Windows.System.VirtualKeyModifiers modifiers,
        Windows.Foundation.TypedEventHandler<KeyboardAccelerator, KeyboardAcceleratorInvokedEventArgs> handler)
    {
        var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
        accelerator.Invoked += handler;
        RootGrid.KeyboardAccelerators.Add(accelerator);
    }
    /* ---------------- Tabs and editors ---------------- */

    private void AddTab(StorageFile? file, string text, bool modified, bool isRtf)
    {
        var editor = new RichEditBox
        {
            AcceptsReturn = true,
            TextWrapping = _wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
            IsSpellCheckEnabled = _spellCheck,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 14,
            BorderThickness = new Thickness(0),
            Margin = new Thickness(0),
        };
        AutomationProperties.SetAutomationId(editor, "Editor");
        AutomationProperties.SetName(editor, "Editor de texto");

        _loading = true;
        editor.Document.SetText(isRtf ? TextSetOptions.FormatRtf : TextSetOptions.None, text ?? "");

        var tab = new DocumentTab
        {
            File = file,
            Path = file?.Path,
            Name = file?.Name ?? "Sin titulo",
            Modified = modified,
            IsRtf = isRtf,
            Editor = editor,
        };
        var host = new Grid { HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch };
        host.Children.Add(editor);
        tab.Host = host;
        var item = new TabViewItem
        {
            Header = tab.Name + (modified ? " *" : ""),
            Content = host,
            IsClosable = true,
            Tag = tab,
        };
        tab.Item = item;

        editor.PointerWheelChanged += (_, args) =>
        {
            try
            {
                var state = Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(Windows.System.VirtualKey.Control);
                if ((state & Windows.UI.Core.CoreVirtualKeyStates.Down) != Windows.UI.Core.CoreVirtualKeyStates.Down) return;
                var delta = args.GetCurrentPoint(editor).Properties.MouseWheelDelta;
                if (delta == 0) return;
                StepFontSize(tab, delta > 0 ? 2 : -2);
                args.Handled = true;
            }
            catch { }
        };

        editor.TextChanged += (_, _) => Editor_TextChanged(tab);
        editor.SelectionChanged += (_, _) => UpdateStatus();
        ApplyEditorTheme(tab);

        _tabs.Add(tab);
        Tabs.TabItems.Add(item);
        Tabs.SelectedItem = item;
        _active = tab;
        UpdateTitle();
        UpdateStatus();
        editor.Focus(FocusState.Programmatic);
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
        {
            _loading = false;
            tab.Modified = modified;
            UpdateTitle();
            UpdateStatus();
        });
    }

    private void Tabs_AddTabButtonClick(TabView sender, object args)
    {
        AddTab(null, "", false, false);
    }

    private async void Tabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
    {
        var tab = args.Tab.Tag as DocumentTab;
        if (tab == null) return;
        if (tab.Modified && !await ConfirmSaveAsync(tab)) return;

        _tabs.Remove(tab);
        Tabs.TabItems.Remove(args.Tab);
        if (_tabs.Count == 0)
            AddTab(null, "", false, false);
        else
            _active = ((Tabs.SelectedItem as TabViewItem)?.Tag as DocumentTab);
        UpdateTitle();
        UpdateStatus();
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        var tab = (Tabs.SelectedItem as TabViewItem)?.Tag as DocumentTab;
        if (tab == null) return;
        _active = tab;
        UpdateTitle();
        UpdateStatus();
    }

    private void Editor_TextChanged(DocumentTab tab)
    {
        if (_loading) return;
        if (!tab.Modified)
        {
            tab.Modified = true;
            UpdateTitle();
        }
        UpdateStatus();
        if (_autoCorrect)
        {
            _autoTimer?.Stop();
            _autoTimer?.Start();
        }
    }

    private void UpdateTitle()
    {
        var name = _active?.Name ?? "Sin titulo";
        var star = _active?.Modified == true ? " *" : "";
        Title = $"Notepad C++ - {name}{star}";
        TitleFileText.Text = $"{name}{star}";
        if (_active != null)
            _active.Item.Header = $"{name}{star}";
    }

    private void UpdateStatus()
    {
        if (!_showStatus || _active == null) return;
        var editor = _active.Editor;
        var doc = editor.Document;
        int line = 1, col = 1, chars = 0;
        try
        {
            int end = doc.GetRange(0, int.MaxValue).EndPosition;
            chars = end;
            if (end > 0)
            {
                doc.GetRange(end - 1, end).GetText(TextGetOptions.None, out var last);
                if (last == "\r") chars = end - 1;
            }
            int pos = Math.Clamp(doc.Selection.StartPosition, 0, end);
            var lineRange = doc.GetRange(pos, pos);
            lineRange.Expand(TextRangeUnit.Line);
            line = Math.Max(1, lineRange.GetIndex(TextRangeUnit.Line));
            col = Math.Max(1, pos - lineRange.StartPosition + 1);
        }
        catch
        {
            doc.GetText(TextGetOptions.None, out var text);
            int pos = Math.Clamp(doc.Selection.StartPosition, 0, text.Length);
            for (int i = 0; i < pos; i++)
            {
                if (text[i] == '\r' || (text[i] == '\n' && (i == 0 || text[i - 1] != '\r')))
                {
                    line++;
                    col = 1;
                }
                else if (text[i] != '\n')
                    col++;
            }
            chars = text.EndsWith("\r") ? text.Length - 1 : text.Length;
        }
        StatusLine.Text = $"Ln {line}, Col {col}";
        StatusChars.Text = $"{chars} caracteres.";
        StatusFormat.Text = _active.IsRtf ? "RTF" : "Texto sin formato";
        StatusZoom.Text = $"{Math.Round((_active.FontSize / 14.0) * 100)}%";
        StatusEncoding.Text = "UTF-8";
    }

    /* ---------------- File operations ---------------- */

    private async void NewTab_Click(object sender, RoutedEventArgs e) => AddTab(null, "", false, false);

    private async void Open_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add(".txt");
        picker.FileTypeFilter.Add(".md");
        picker.FileTypeFilter.Add(".rtf");
        picker.FileTypeFilter.Add("*");
        var file = await picker.PickSingleFileAsync();
        if (file == null) return;
        try
        {
            var text = await ReadTextFileAsync(file);
            AddTab(file, text, false, file.FileType.Equals(".rtf", StringComparison.OrdinalIgnoreCase));
            AddRecent(file.Path);
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Abrir", $"No se pudo abrir el archivo.\n{ex.Message}");
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        if (_active.File == null)
            await SaveTabAsAsync(_active);
        else
            await SaveTabAsync(_active);
    }

    private async void SaveAs_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        await SaveTabAsAsync(_active);
    }

    private async Task<bool> SaveTabAsAsync(DocumentTab tab)
    {
        var picker = new FileSavePicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        picker.SuggestedFileName = Path.GetFileNameWithoutExtension(tab.Name);
        picker.FileTypeChoices.Add("Texto", new List<string> { ".txt" });
        picker.FileTypeChoices.Add("Markdown", new List<string> { ".md" });
        picker.FileTypeChoices.Add("RTF", new List<string> { ".rtf" });
        var file = await picker.PickSaveFileAsync();
        if (file == null) return false;
        tab.File = file;
        tab.Path = file.Path;
        tab.Name = file.Name;
        tab.IsRtf = file.FileType.Equals(".rtf", StringComparison.OrdinalIgnoreCase);
        return await SaveTabAsync(tab);
    }

    private async Task<bool> SaveTabAsync(DocumentTab tab)
    {
        if (tab.File == null && string.IsNullOrEmpty(tab.Path)) return await SaveTabAsAsync(tab);
        try
        {
            tab.Editor.Document.GetText(tab.IsRtf ? TextGetOptions.FormatRtf : TextGetOptions.None, out var text);
            if (!tab.IsRtf)
                text = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
            if (tab.File != null)
                await FileIO.WriteTextAsync(tab.File, text);
            else
                File.WriteAllText(tab.Path!, text, new UTF8Encoding(false));
            tab.Modified = false;
            UpdateTitle();
            AddRecent(tab.Path);
            return true;
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Guardar", $"No se pudo guardar el archivo.\n{ex.Message}");
            return false;
        }
    }

    private static async Task<string> ReadTextFileAsync(StorageFile file)
    {
        var buffer = await FileIO.ReadBufferAsync(file);
        var bytes = new byte[buffer.Length];
        using (var reader = DataReader.FromBuffer(buffer))
            reader.ReadBytes(bytes);
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
        try
        {
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    private async Task<bool> ConfirmSaveAsync(DocumentTab tab)
    {
        var dialog = new ContentDialog
        {
            Title = "Cambios sin guardar",
            Content = $"¿Quieres guardar los cambios de \"{tab.Name}\"?",
            PrimaryButtonText = "Guardar",
            SecondaryButtonText = "Descartar",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.RequestedTheme,
        };
        var result = await ShowDialogAsync(dialog);
        if (result == ContentDialogResult.Primary)
            return await SaveTabAsync(tab);
        return result == ContentDialogResult.Secondary;
    }

    private async Task<bool> ConfirmCloseAllAsync()
    {
        foreach (var tab in _tabs.Where(t => t.Modified).ToList())
            if (!await ConfirmSaveAsync(tab)) return false;
        return true;
    }

    private async void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_allowClose) return;
        args.Cancel = true;
        if (_closing) return;
        _closing = true;
        try
        {
            if (await ConfirmCloseAllAsync())
            {
                _allowClose = true;
                SaveSession();
                Close();
            }
        }
        finally
        {
            _closing = false;
        }
    }

    private async void Exit_Click(object sender, RoutedEventArgs e)
    {
        if (await ConfirmCloseAllAsync())
        {
            _allowClose = true;
            SaveSession();
            Close();
        }
    }

    /* ---------------- Extra tools (paridad con NotepadCpp Win32) ---------------- */

    private void NewWindow_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (AppEnvironment.IsPackaged)
            {
                var family = Windows.ApplicationModel.Package.Current.Id.FamilyName;
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"shell:AppsFolder\\{family}!App",
                    UseShellExecute = true,
                });
            }
            else
            {
                var exe = Environment.ProcessPath ?? Process.GetCurrentProcess().MainModule?.FileName;
                if (!string.IsNullOrEmpty(exe))
                    Process.Start(new ProcessStartInfo { FileName = exe, UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            _ = ShowMessageAsync("Nueva ventana", ex.Message);
        }
    }

    private void NewMarkdownTab_Click(object sender, RoutedEventArgs e)
    {
        AddTab(null, "", false, false);
        var tab = _tabs[^1];
        tab.Name = "Sin titulo.md";
        tab.Item.Header = tab.Name + (tab.Modified ? " *" : "");
        UpdateTitle();
    }

    private void SaveAll_Click(object sender, RoutedEventArgs e) => _ = SaveAllAsync();

    private async Task SaveAllAsync()
    {
        foreach (var tab in _tabs.Where(t => t.Modified).ToList())
        {
            bool ok = tab.File == null && string.IsNullOrEmpty(tab.Path)
                ? await SaveTabAsAsync(tab)
                : await SaveTabAsync(tab);
            if (!ok) return;
        }
    }

    private void CloseWindow_Click(object sender, RoutedEventArgs e) => Exit_Click(sender, e);

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        _active.Editor.Document.Selection.SetText(TextSetOptions.None, "");
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private void FindNext_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_lastFind)) { Find_Click(sender, e); return; }
        FindNext(_lastFind, _lastMatchCase, _lastWholeWord);
    }

    private void FindPrev_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_lastFind)) { Find_Click(sender, e); return; }
        FindPrev(_lastFind, _lastMatchCase, _lastWholeWord);
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static bool IsWholeWordAt(string text, int index, int length)
    {
        bool left = index == 0 || !IsWordChar(text[index - 1]);
        bool right = index + length >= text.Length || !IsWordChar(text[index + length]);
        return left && right;
    }

    private static int FindNextIndex(string text, string find, int start, bool matchCase, bool wholeWord)
    {
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int limit = text.Length - find.Length;
        int idx = Math.Max(0, start);
        while (idx <= limit)
        {
            int found = text.IndexOf(find, idx, comparison);
            if (found < 0) return -1;
            if (!wholeWord || IsWholeWordAt(text, found, find.Length)) return found;
            idx = found + 1;
        }
        return -1;
    }

    private static int FindPrevIndex(string text, string find, int start, bool matchCase, bool wholeWord)
    {
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        int from = Math.Min(start, text.Length - find.Length);
        for (int i = from; i >= 0; i--)
        {
            if (string.Compare(text, i, find, 0, find.Length, comparison) == 0 &&
                (!wholeWord || IsWholeWordAt(text, i, find.Length)))
                return i;
        }
        return -1;
    }

    private void FindPrev(string find, bool matchCase, bool wholeWord)
    {
        if (_active == null || string.IsNullOrEmpty(find)) return;
        var editor = _active.Editor;
        editor.Document.GetText(TextGetOptions.None, out var text);
        if (string.IsNullOrEmpty(text)) return;
        int anchor = editor.Document.Selection.StartPosition;
        int start = anchor - 1;
        if (start < 0) start = text.Length - 1;
        int idx = FindPrevIndex(text, find, start, matchCase, wholeWord);
        if (idx < 0 && anchor > 0)
            idx = FindPrevIndex(text, find, text.Length - 1, matchCase, wholeWord);
        if (idx >= 0)
        {
            editor.Document.Selection.SetRange(idx, idx + find.Length);
            editor.Focus(FocusState.Programmatic);
        }
    }

    private async void GoTo_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var box = new NumberBox
        {
            Header = "Número de línea",
            Minimum = 1,
            Value = 1,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
        };
        var dialog = new ContentDialog
        {
            Title = "Ir a línea",
            Content = box,
            PrimaryButtonText = "Ir",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.RequestedTheme,
        };
        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
        double value = double.IsNaN(box.Value) ? 1 : box.Value;
        int targetLine = Math.Max(1, (int)value);
        _active.Editor.Document.GetText(TextGetOptions.None, out var text);
        int pos = 0, line = 1;
        while (line < targetLine && pos < text.Length)
        {
            if (text[pos] == '\r' || (text[pos] == '\n' && (pos == 0 || text[pos - 1] != '\r')))
                line++;
            pos++;
        }
        _active.Editor.Document.Selection.SetRange(pos, pos);
        _active.Editor.Focus(FocusState.Programmatic);
        UpdateStatus();
    }

    private void DateTime_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        _active.Editor.Document.Selection.SetText(TextSetOptions.None, DateTime.Now.ToString("HH:mm dd/MM/yyyy"));
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private void IndentIncrease_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var p = _active.Editor.Document.Selection.ParagraphFormat;
        p.SetIndents(Math.Min(720f, p.FirstLineIndent + 18), Math.Min(720f, p.LeftIndent + 18), p.RightIndent);
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private void IndentDecrease_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var p = _active.Editor.Document.Selection.ParagraphFormat;
        p.SetIndents(Math.Max(0f, p.FirstLineIndent - 18), Math.Max(0f, p.LeftIndent - 18), p.RightIndent);
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private async void Font_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var families = new List<string> { "Consolas", "Cascadia Code", "Segoe UI", "Calibri", "Arial", "Times New Roman", "Courier New", "Georgia", "Verdana" };
        if (!families.Contains(_active.FontFamilyName)) families.Insert(0, _active.FontFamilyName);
        var combo = new ComboBox { Header = "Fuente", ItemsSource = families, SelectedItem = _active.FontFamilyName };
        if (combo.SelectedItem == null) combo.SelectedIndex = 0;
        var size = new NumberBox
        {
            Header = "Tamaño",
            Minimum = 8,
            Maximum = 48,
            Value = _active.FontSize,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
        };
        var panel = new StackPanel { Spacing = 10, Width = 360 };
        panel.Children.Add(combo);
        panel.Children.Add(size);
        var dialog = new ContentDialog
        {
            Title = "Fuente",
            Content = panel,
            PrimaryButtonText = "Aplicar",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.RequestedTheme,
        };
        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
        var tab = _active;
        tab.FontFamilyName = combo.SelectedItem as string ?? tab.FontFamilyName;
        double value = double.IsNaN(size.Value) ? tab.FontSize : size.Value;
        ApplyTabFont(tab, value);
    }

    private void ApplyTabFont(DocumentTab tab, double size)
    {
        tab.FontSize = Math.Clamp(size, 8, 48);
        try
        {
            var doc = tab.Editor.Document;
            var fmt = doc.GetDefaultCharacterFormat();
            fmt.Name = tab.FontFamilyName;
            fmt.Size = (float)tab.FontSize;
            doc.SetDefaultCharacterFormat(fmt);
            doc.GetText(TextGetOptions.None, out var text);
            if (!string.IsNullOrEmpty(text))
            {
                var cf = doc.GetRange(0, text.Length).CharacterFormat;
                cf.Name = tab.FontFamilyName;
                cf.Size = (float)tab.FontSize;
            }
            tab.Editor.FontFamily = new FontFamily(tab.FontFamilyName);
            tab.Editor.FontSize = tab.FontSize;
        }
        catch { }
        if (_active == tab) UpdateStatus();
    }

    private void ZoomIn_Click(object sender, RoutedEventArgs e) => StepFontSize(_active, 2);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => StepFontSize(_active, -2);

    private void ZoomReset_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        SetTabFontSize(_active, 14, true);
        UpdateStatus();
    }

    private async void BingSearch_Click(object sender, RoutedEventArgs e) => await SearchBingAsync("https://www.bing.com/search?q=");
    private async void BingDefine_Click(object sender, RoutedEventArgs e) => await SearchBingAsync("https://www.bing.com/search?q=define+");

    private async Task SearchBingAsync(string prefix)
    {
        if (_active == null) return;
        _active.Editor.Document.Selection.GetText(TextGetOptions.None, out var selected);
        string query = selected;
        if (string.IsNullOrWhiteSpace(query))
            _active.Editor.Document.GetText(TextGetOptions.None, out query);
        query = (query ?? "").Trim();
        if (query.Length > 300) query = query[..300];
        if (string.IsNullOrWhiteSpace(query)) return;
        await Windows.System.Launcher.LaunchUriAsync(new Uri(prefix + Uri.EscapeDataString(query)));
    }

    private async void MarkdownPreview_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        _active.Editor.Document.GetText(TextGetOptions.None, out var md);
        var dialog = new ContentDialog
        {
            Title = "Markdown — con formato",
            Content = new ScrollViewer
            {
                Content = BuildMarkdownBlock(md),
                MinWidth = 520,
                MaxHeight = 520,
                Padding = new Thickness(4),
            },
            CloseButtonText = "Cerrar",
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.RequestedTheme,
        };
        await ShowDialogAsync(dialog);
    }

    private async void MarkdownSyntax_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        _active.Editor.Document.GetText(TextGetOptions.None, out var md);
        var box = new TextBox
        {
            Text = (md ?? "").Replace("\r\n", "\n").Replace('\r', '\n'),
            IsReadOnly = true,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 13,
            Width = 600,
            Height = 480,
        };
        var dialog = new ContentDialog
        {
            Title = "Markdown — sintaxis",
            Content = box,
            CloseButtonText = "Cerrar",
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.RequestedTheme,
        };
        await ShowDialogAsync(dialog);
    }

    private RichTextBlock BuildMarkdownBlock(string md)
    {
        var block = new RichTextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true, MaxWidth = 560 };
        bool code = false;
        var normalized = (md ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
        foreach (var raw in normalized.Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.StartsWith("```")) { code = !code; continue; }
            var p = new Paragraph { Margin = new Thickness(0, 2, 0, 2) };
            if (code)
            {
                p.FontFamily = new FontFamily("Consolas");
                p.FontSize = 12;
                p.LineHeight = 16;
                AddMarkdownRuns(p, line);
            }
            else if (line.StartsWith("### "))
            { p.FontSize = 16; p.FontWeight = FontWeights.Bold; AddMarkdownRuns(p, line[4..]); }
            else if (line.StartsWith("## "))
            { p.FontSize = 20; p.FontWeight = FontWeights.Bold; AddMarkdownRuns(p, line[3..]); }
            else if (line.StartsWith("# "))
            { p.FontSize = 24; p.FontWeight = FontWeights.Bold; AddMarkdownRuns(p, line[2..]); }
            else if (line.StartsWith("- ") || line.StartsWith("* "))
            { AddMarkdownRuns(p, "• " + line[2..]); }
            else
                AddMarkdownRuns(p, line);
            block.Blocks.Add(p);
        }
        return block;
    }

    private void AddMarkdownRuns(Paragraph p, string text)
    {
        var pattern = new Regex(@"(\*\*.+?\*\*|\*[^*]+?\*|`[^`]+?`)");
        int pos = 0;
        foreach (Match m in pattern.Matches(text))
        {
            if (m.Index > pos) p.Inlines.Add(new Run { Text = text.Substring(pos, m.Index - pos) });
            var token = m.Value;
            if (token.StartsWith("**"))
                p.Inlines.Add(new Run { Text = token[2..^2], FontWeight = FontWeights.Bold });
            else if (token.StartsWith("`"))
                p.Inlines.Add(new Run { Text = token[1..^1], FontFamily = new FontFamily("Consolas") });
            else
                p.Inlines.Add(new Run { Text = token[1..^1], FontStyle = Windows.UI.Text.FontStyle.Italic });
            pos = m.Index + m.Length;
        }
        if (pos < text.Length) p.Inlines.Add(new Run { Text = text.Substring(pos) });
    }

    private void About_Click(object sender, RoutedEventArgs e) => _ = ShowAboutAsync();

    private async Task ShowAboutAsync()
    {
        string version = AppEnvironment.Version;
        var panel = new StackPanel { Spacing = 8, Width = 420 };
        panel.Children.Add(new TextBlock { Text = "Notepad C++ (WinUI 3)", FontSize = 20, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold });
        panel.Children.Add(new TextBlock { Text = $"Versión {version}", Opacity = 0.7 });
        panel.Children.Add(new TextBlock
        {
            Text = "Editor con pestañas, tablas e imágenes RTF, herramientas de escritura con LM Studio, temas claro/oscuro con Mica, búsqueda, zoom y vista previa de Markdown.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.85,
        });
        var dialog = new ContentDialog
        {
            Title = "Acerca de",
            Content = panel,
            CloseButtonText = "Cerrar",
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.RequestedTheme,
        };
        await ShowDialogAsync(dialog);
    }

    private void Manual_Click(object sender, RoutedEventArgs e) => _ = OpenManualAsync();

    private async Task OpenManualAsync()
    {
        try
        {
            var path = AppEnvironment.ManualFile;
            if (!File.Exists(path))
            {
                await ShowMessageAsync("Manual de uso", "No se encontró Manual.html junto a la aplicación.");
                return;
            }
            var file = await StorageFile.GetFileFromPathAsync(path);
            if (!await Windows.System.Launcher.LaunchFileAsync(file))
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Manual de uso", $"No se pudo abrir el manual.\n{ex.Message}");
        }
    }

    /* ---------------- Keyboard accelerators ---------------- */

    private void AccelNew(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { NewTab_Click(null!, null!); args.Handled = true; }

    private void AccelNewWindow(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { NewWindow_Click(null!, null!); args.Handled = true; }

    private void AccelOpen(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { Open_Click(null!, null!); args.Handled = true; }

    private void AccelSave(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { Save_Click(null!, null!); args.Handled = true; }

    private void AccelSaveAs(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { SaveAs_Click(null!, null!); args.Handled = true; }

    private void AccelSaveAll(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { SaveAll_Click(null!, null!); args.Handled = true; }

    private void AccelCloseTab(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { CloseTab_Click(null!, null!); args.Handled = true; }

    private void AccelCloseWindow(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { CloseWindow_Click(null!, null!); args.Handled = true; }

    private void AccelBold(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { Bold_Click(null!, null!); args.Handled = true; }

    private void AccelItalic(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { Italic_Click(null!, null!); args.Handled = true; }

    private void AccelStrike(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { Strike_Click(null!, null!); args.Handled = true; }

    private void AccelSelectAll(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { SelectAll_Click(null!, null!); args.Handled = true; }

    private void AccelFind(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { Find_Click(null!, null!); args.Handled = true; }

    private void AccelFindNext(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { FindNext_Click(null!, null!); args.Handled = true; }

    private void AccelFindPrev(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { FindPrev_Click(null!, null!); args.Handled = true; }

    private void AccelGoTo(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { GoTo_Click(null!, null!); args.Handled = true; }

    private void AccelDateTime(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { DateTime_Click(null!, null!); args.Handled = true; }

    private void AccelPrint(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { Print_Click(null!, null!); args.Handled = true; }

    private void AccelZoomReset(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { ZoomReset_Click(null!, null!); args.Handled = true; }

    private void AccelManual(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { Manual_Click(null!, null!); args.Handled = true; }

    /* ---------------- Recent files ---------------- */

    private void AddRecent(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        _recent.RemoveAll(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
        _recent.Insert(0, path);
        try
        {
            if (SettingsStore.TryGetValue("RecentFiles", out var cur) && cur is string cj)
            {
                var stored = JsonSerializer.Deserialize<string[]>(cj) ?? Array.Empty<string>();
                foreach (var p in stored)
                {
                    if (!_recent.Contains(p, StringComparer.OrdinalIgnoreCase))
                        _recent.Add(p);
                }
            }
            while (_recent.Count > 10) _recent.RemoveAt(_recent.Count - 1);
            SettingsStore.Set("RecentFiles", JsonSerializer.Serialize(_recent));
        }
        catch { }
        RebuildRecentMenu();
    }

    private void RebuildRecentMenu()
    {
        if (RecentMenu == null) return;
        RecentMenu.Items.Clear();
        if (_recent.Count == 0)
        {
            RecentMenu.Items.Add(new MenuFlyoutItem { Text = "(vacío)", IsEnabled = false });
            return;
        }
        foreach (var path in _recent)
        {
            var item = new MenuFlyoutItem { Text = Path.GetFileName(path), Tag = path };
            ToolTipService.SetToolTip(item, path);
            item.Click += RecentItem_Click;
            RecentMenu.Items.Add(item);
        }
        RecentMenu.Items.Add(new MenuFlyoutSeparator());
        var clear = new MenuFlyoutItem { Text = "Borrar lista" };
        clear.Click += (_, _) =>
        {
            _recent.Clear();
            SettingsStore.Remove("RecentFiles");
            RebuildRecentMenu();
        };
        RecentMenu.Items.Add(clear);
    }

    private async void RecentItem_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuFlyoutItem item || item.Tag is not string path) return;
        try
        {
            var file = await StorageFile.GetFileFromPathAsync(path);
            var text = await ReadTextFileAsync(file);
            AddTab(file, text, false, file.FileType.Equals(".rtf", StringComparison.OrdinalIgnoreCase));
            AddRecent(path);
        }
        catch (Exception ex)
        {
            _recent.Remove(path);
            RebuildRecentMenu();
            await ShowMessageAsync("Recientes", $"No se pudo abrir el archivo.\n{ex.Message}");
        }
    }

    /* ---------------- Printing ---------------- */

    private async void PageSetup_Click(object sender, RoutedEventArgs e)
    {
        var sizeCombo = new ComboBox
        {
            Header = "Tamaño de papel",
            ItemsSource = new[] { "A4", "Carta", "Legal", "Oficio" },
            SelectedItem = _pageSizeName,
        };
        if (sizeCombo.SelectedItem == null) sizeCombo.SelectedIndex = 0;
        var orientCombo = new ComboBox
        {
            Header = "Orientación",
            ItemsSource = new[] { "Vertical", "Horizontal" },
            SelectedIndex = _pageLandscape ? 1 : 0,
        };
        var marginBox = new NumberBox
        {
            Header = "Márgenes (cm)",
            Minimum = 0.5,
            Maximum = 5,
            SmallChange = 0.5,
            Value = _pageMarginCm,
            SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
        };
        var note = new TextBlock
        {
            Text = "El papel y la orientación se aplican al abrir el diálogo de impresión; también puedes cambiarlos allí.",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
            FontSize = 12,
        };
        var panel = new StackPanel { Spacing = 10, Width = 380 };
        panel.Children.Add(sizeCombo);
        panel.Children.Add(orientCombo);
        panel.Children.Add(marginBox);
        panel.Children.Add(note);
        var dialog = new ContentDialog
        {
            Title = "Configurar página",
            Content = panel,
            PrimaryButtonText = "Aceptar",
            CloseButtonText = "Cancelar",
            DefaultButton = ContentDialogButton.Primary,
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.RequestedTheme,
        };
        if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;
        _pageSizeName = sizeCombo.SelectedItem as string ?? "A4";
        _pageLandscape = orientCombo.SelectedIndex == 1;
        _pageMarginCm = double.IsNaN(marginBox.Value) ? 2.0 : Math.Clamp(marginBox.Value, 0.5, 5.0);
        SaveSettings();
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        _active.Editor.Document.GetText(TextGetOptions.None, out _printText);
        _printFontFamily = _active.FontFamilyName;
        _printFontSize = Math.Clamp(_active.FontSize, 8, 14);
        _ = ShowPrintDialogAsync();
    }

    private async Task ShowPrintDialogAsync()
    {
        try
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            _printManager = PrintManagerInterop.GetForWindow(hwnd);
            _printManager.PrintTaskRequested -= OnPrintTaskRequested;
            _printManager.PrintTaskRequested += OnPrintTaskRequested;
            _printDocument = new PrintDocument();
            _printDocument.Paginate += OnPrintPaginate;
            _printDocument.GetPreviewPage += OnPrintGetPreviewPage;
            _printDocument.AddPages += OnPrintAddPages;
            _printSource = _printDocument.DocumentSource;
            await PrintManagerInterop.ShowPrintUIForWindowAsync(hwnd);
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Imprimir", ex.Message);
        }
    }

    private void OnPrintTaskRequested(PrintManager sender, PrintTaskRequestedEventArgs args)
    {
        var task = args.Request.CreatePrintTask("Notepad C++", request =>
        {
            try
            {
                if (_printSource != null)
                    request.SetSource(_printSource);
            }
            catch { }
        });
        try
        {
            task.Options.Orientation = _pageLandscape
                ? PrintOrientation.Landscape
                : PrintOrientation.Portrait;
        }
        catch { }
        try
        {
            task.Options.MediaSize = _pageSizeName switch
            {
                "Carta" => PrintMediaSize.NorthAmericaLetter,
                "Legal" => PrintMediaSize.NorthAmericaLegal,
                "Oficio" => PrintMediaSize.OtherMetricFolio,
                _ => PrintMediaSize.IsoA4,
            };
        }
        catch { }
    }

    private void OnPrintPaginate(object sender, PaginateEventArgs e)
    {
        if (_printDocument == null) return;
        _printPages.Clear();
        var lines = _printText.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        var desc = e.PrintTaskOptions.GetPageDescription(0);
        double pageWidth = desc.PageSize.Width;
        double pageHeight = desc.PageSize.Height;
        double margin = Math.Clamp(_pageMarginCm * 37.795, 12, Math.Min(pageWidth, pageHeight) / 4);
        double usableWidth = Math.Max(100, pageWidth - margin * 2);
        double usableHeight = Math.Max(100, pageHeight - margin * 2);
        double fontSize = Math.Clamp(_printFontSize, 8, 14);
        double lineHeight = fontSize * 1.45;
        int charsPerLine = Math.Max(20, (int)(usableWidth / Math.Max(4.5, fontSize * 0.6)));
        var wrapped = new List<string>();
        foreach (var line in lines)
        {
            if (line.Length == 0) { wrapped.Add(""); continue; }
            for (int i = 0; i < line.Length; i += charsPerLine)
                wrapped.Add(line.Substring(i, Math.Min(charsPerLine, line.Length - i)));
        }
        int linesPerPage = Math.Max(10, (int)(usableHeight / lineHeight));
        for (int i = 0; i < wrapped.Count; i += linesPerPage)
        {
            var chunk = string.Join("\n", wrapped.Skip(i).Take(linesPerPage));
            var block = new TextBlock
            {
                Text = chunk,
                FontFamily = new FontFamily(_printFontFamily),
                FontSize = fontSize,
                Foreground = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 0, 0, 0)),
                TextWrapping = TextWrapping.Wrap,
                Width = usableWidth,
                Height = usableHeight,
                Margin = new Thickness(margin),
            };
            _printPages.Add(block);
        }
        if (_printPages.Count == 0)
            _printPages.Add(new TextBlock { Text = " " });
        _printDocument.SetPreviewPageCount(_printPages.Count, PreviewPageCountType.Final);
    }

    private void OnPrintGetPreviewPage(object sender, GetPreviewPageEventArgs e)
    {
        if (_printDocument != null && e.PageNumber - 1 < _printPages.Count)
            _printDocument.SetPreviewPage(e.PageNumber, _printPages[e.PageNumber - 1]);
    }

    private void OnPrintAddPages(object sender, AddPagesEventArgs e)
    {
        if (_printDocument == null) return;
        foreach (var page in _printPages)
            _printDocument.AddPage(page);
        _printDocument.AddPagesComplete();
    }

    private async void CloseTab_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        if (_active.Modified && !await ConfirmSaveAsync(_active)) return;
        _tabs.Remove(_active);
        Tabs.TabItems.Remove(_active.Item);
        if (_tabs.Count == 0) AddTab(null, "", false, false);
        else _active = ((Tabs.SelectedItem as TabViewItem)?.Tag as DocumentTab);
        UpdateTitle();
        UpdateStatus();
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ContentDialog
        {
            Title = title,
            Content = message,
            CloseButtonText = "Aceptar",
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.RequestedTheme,
        };
        await ShowDialogAsync(dialog);
    }

    private async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
    {
        if (_dialogOpen) return ContentDialogResult.None;
        _dialogOpen = true;
        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            _dialogOpen = false;
        }
    }

    /* ---------------- Editing commands ---------------- */

    private void Undo_Click(object sender, RoutedEventArgs e) { _active?.Editor.Document.Undo(); }
    private void Redo_Click(object sender, RoutedEventArgs e) { _active?.Editor.Document.Redo(); }

    private void Cut_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        _active.Editor.Document.Selection.Cut();
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        _active?.Editor.Document.Selection.Copy();
    }

    private void Paste_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        _active.Editor.Document.Selection.Paste(0);
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        _active.Editor.Document.Selection.SetRange(0, int.MaxValue);
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private void Bold_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var f = _active.Editor.Document.Selection.CharacterFormat;
        f.Bold = f.Bold == FormatEffect.On ? FormatEffect.Off : FormatEffect.On;
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private void Italic_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var f = _active.Editor.Document.Selection.CharacterFormat;
        f.Italic = f.Italic == FormatEffect.On ? FormatEffect.Off : FormatEffect.On;
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private void Strike_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var f = _active.Editor.Document.Selection.CharacterFormat;
        f.Strikethrough = f.Strikethrough == FormatEffect.On ? FormatEffect.Off : FormatEffect.On;
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private void ClearFormat_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var f = _active.Editor.Document.Selection.CharacterFormat;
        f.Bold = FormatEffect.Off;
        f.Italic = FormatEffect.Off;
        f.Underline = UnderlineType.None;
        f.Strikethrough = FormatEffect.Off;
        f.Size = (float)_active.FontSize;
        f.Name = _active.FontFamilyName;
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private void Heading1_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var f = _active.Editor.Document.Selection.CharacterFormat;
        f.Size = 26;
        f.Bold = FormatEffect.On;
        f.Name = "Segoe UI";
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private void Heading2_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var f = _active.Editor.Document.Selection.CharacterFormat;
        f.Size = 20;
        f.Bold = FormatEffect.On;
        f.Name = "Segoe UI";
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private void Body_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var f = _active.Editor.Document.Selection.CharacterFormat;
        f.Size = 14;
        f.Bold = FormatEffect.Off;
        f.Name = _active.FontFamilyName;
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private void Bullet_Click(object sender, RoutedEventArgs e) => InsertPrefix("\u2022 ");
    private void Numbered_Click(object sender, RoutedEventArgs e) => InsertPrefix("1. ");

    private void InsertPrefix(string prefix)
    {
        if (_active == null) return;
        _active.Editor.Document.Selection.SetText(TextSetOptions.None, prefix);
        _active.Editor.Focus(FocusState.Programmatic);
    }

    /* ---------------- RTF table and image ---------------- */

    private void InsertTable_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        const string rtf =
            "{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0 Segoe UI;}}"
            + "\\trowd\\trgaph108\\trleft-108\\cellx2400\\cellx4800\\cellx7200"
            + "\\pard\\intbl\\b Columna 1\\b0\\cell\\b Columna 2\\b0\\cell\\b Columna 3\\b0\\cell\\row"
            + "\\trowd\\trgaph108\\trleft-108\\cellx2400\\cellx4800\\cellx7200"
            + "\\pard\\intbl Texto\\cell Texto\\cell Texto\\cell\\row\\pard\\par}";
        _active.Editor.Document.Selection.SetText(TextSetOptions.FormatRtf, rtf);
        _active.Modified = true;
        UpdateTitle();
        _active.Editor.Focus(FocusState.Programmatic);
    }

    private async void InsertImage_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var picker = new FileOpenPicker();
        InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        var file = await picker.PickSingleFileAsync();
        if (file == null) return;
        try
        {
            uint width, height;
            using (var stream = await file.OpenAsync(FileAccessMode.Read))
            {
                var decoder = await BitmapDecoder.CreateAsync(stream);
                width = decoder.PixelWidth;
                height = decoder.PixelHeight;
            }
            var buffer = await FileIO.ReadBufferAsync(file);
            if (buffer.Length > 8 * 1024 * 1024)
            {
                await ShowMessageAsync("Insertar imagen", "La imagen es demasiado grande (máximo 8 MB).");
                return;
            }
            var bytes = new byte[buffer.Length];
            using (var reader = DataReader.FromBuffer(buffer)) reader.ReadBytes(bytes);
            var isPng = file.FileType.Equals(".png", StringComparison.OrdinalIgnoreCase);
            var sb = new StringBuilder(bytes.Length * 2 + 256);
            int gw = (int)width * 15, gh = (int)height * 15;
            if (gw > 8000) { gh = gh * 8000 / gw; gw = 8000; }
            if (gh > 8000) { gw = gw * 8000 / gh; gh = 8000; }
            sb.Append("{\\rtf1\\ansi{\\pict\\").Append(isPng ? "png" : "jpeg").Append("blip")
              .Append("\\picw").Append(width).Append("\\pich").Append(height)
              .Append("\\picwgoal").Append(gw).Append("\\pichgoal").Append(gh).Append('\n');
            foreach (var b in bytes) sb.Append(b.ToString("x2"));
            sb.Append("}}");
            _active.Editor.Document.Selection.SetText(TextSetOptions.FormatRtf, sb.ToString());
            _active.Modified = true;
            UpdateTitle();
            _active.Editor.Focus(FocusState.Programmatic);
        }
        catch (Exception ex)
        {
            await ShowMessageAsync("Insertar imagen", $"No se pudo insertar la imagen.\n{ex.Message}");
        }
    }

    /* ---------------- Find and replace ---------------- */

    private async void Find_Click(object sender, RoutedEventArgs e)
    {
        var findBox = new TextBox { Header = "Buscar", PlaceholderText = "Texto a buscar" };
        var replaceBox = new TextBox { Header = "Reemplazar", PlaceholderText = "Texto de reemplazo" };
        var matchCase = new CheckBox { Content = "Coincidir mayúsculas" };
        var wholeWord = new CheckBox { Content = "Palabra completa" };
        var findNext = new Button { Content = "Buscar siguiente" };
        var replace = new Button { Content = "Reemplazar" };
        var replaceAll = new Button { Content = "Reemplazar todo" };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(findNext);
        buttons.Children.Add(replace);
        buttons.Children.Add(replaceAll);
        var panel = new StackPanel { Spacing = 8, Width = 460 };
        panel.Children.Add(findBox);
        panel.Children.Add(replaceBox);
        panel.Children.Add(matchCase);
        panel.Children.Add(wholeWord);
        panel.Children.Add(buttons);

        findNext.Click += (_, _) => FindNext(findBox.Text, matchCase.IsChecked == true, wholeWord.IsChecked == true);
        replace.Click += (_, _) => ReplaceOne(findBox.Text, replaceBox.Text, matchCase.IsChecked == true, wholeWord.IsChecked == true);
        replaceAll.Click += (_, _) => ReplaceAll(findBox.Text, replaceBox.Text, matchCase.IsChecked == true, wholeWord.IsChecked == true);

        var dialog = new ContentDialog
        {
            Title = "Buscar y reemplazar",
            Content = panel,
            CloseButtonText = "Cerrar",
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.RequestedTheme,
        };
        await ShowDialogAsync(dialog);
    }

    private void FindNext(string find, bool matchCase, bool wholeWord)
    {
        if (_active == null || string.IsNullOrEmpty(find)) return;
        _lastFind = find;
        _lastMatchCase = matchCase;
        _lastWholeWord = wholeWord;
        var editor = _active.Editor;
        editor.Document.GetText(TextGetOptions.None, out var text);
        int start = Math.Clamp(editor.Document.Selection.EndPosition, 0, text.Length);
        int idx = FindNextIndex(text, find, start, matchCase, wholeWord);
        if (idx < 0 && start > 0)
            idx = FindNextIndex(text, find, 0, matchCase, wholeWord);
        if (idx >= 0)
        {
            editor.Document.Selection.SetRange(idx, idx + find.Length);
            editor.Focus(FocusState.Programmatic);
        }
    }

    private void ReplaceOne(string find, string replace, bool matchCase, bool wholeWord)
    {
        if (_active == null || string.IsNullOrEmpty(find)) return;
        var editor = _active.Editor;
        editor.Document.Selection.GetText(TextGetOptions.None, out var selected);
        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        bool matches = string.Equals(selected, find, comparison);
        if (matches && wholeWord)
        {
            editor.Document.GetText(TextGetOptions.None, out var text);
            int pos = Math.Clamp(editor.Document.Selection.StartPosition, 0, text.Length);
            matches = IsWholeWordAt(text, pos, find.Length);
        }
        if (matches)
        {
            editor.Document.Selection.SetText(TextSetOptions.None, replace ?? "");
            _active.Modified = true;
            UpdateTitle();
            editor.Focus(FocusState.Programmatic);
        }
        else
        {
            FindNext(find, matchCase, wholeWord);
        }
    }

    private void ReplaceAll(string find, string replace, bool matchCase, bool wholeWord)
    {
        if (_active == null || string.IsNullOrEmpty(find)) return;
        var editor = _active.Editor;
        editor.Document.GetText(TextGetOptions.None, out var text);
        var pattern = Regex.Escape(find);
        if (wholeWord) pattern = $"\\b{pattern}\\b";
        var options = matchCase ? RegexOptions.None : RegexOptions.IgnoreCase;
        var updated = Regex.Replace(text, pattern, _ => replace ?? "", options);
        editor.Document.SetText(TextSetOptions.None, updated);
        _active.Modified = true;
        UpdateTitle();
    }

    /* ---------------- Settings ---------------- */

    private void LoadSettings()
    {
        try
        {
            if (SettingsStore.TryGetValue("Theme", out var theme))
                _theme = (theme as string) switch { "Light" => ElementTheme.Light, "Dark" => ElementTheme.Dark, _ => ElementTheme.Default };
            if (SettingsStore.TryGetValue("Wrap", out var wrap) && wrap is bool w) _wrap = w;
            if (SettingsStore.TryGetValue("Spell", out var spell) && spell is bool s) _spellCheck = s;
            if (SettingsStore.TryGetValue("AutoCorrect", out var auto) && auto is bool a) _autoCorrect = a;
            if (SettingsStore.TryGetValue("ShowStatus", out var status) && status is bool st) _showStatus = st;
            if (SettingsStore.TryGetValue("Session", out var session) && session is bool se) _sessionRestore = se;
            if (SettingsStore.TryGetValue("LmEndpoint", out var ep) && ep is string eps) _lmEndpoint = eps;
            if (SettingsStore.TryGetValue("LmModel", out var model) && model is string mm) _lmModel = mm;
            if (SettingsStore.TryGetValue("RecentFiles", out var recent) && recent is string rj)
            {
                try
                {
                    var list = JsonSerializer.Deserialize<string[]>(rj);
                    if (list != null) _recent.AddRange(list);
                }
                catch { }
            }
            if (SettingsStore.TryGetValue("PageSize", out var ps) && ps is string pss) _pageSizeName = pss;
            if (SettingsStore.TryGetValue("PageLandscape", out var pl) && pl is bool pll) _pageLandscape = pll;
            if (SettingsStore.TryGetValue("PageMarginCm", out var pm) && pm is double pmm) _pageMarginCm = pmm;
        }
        catch (Exception ex) { Debug.WriteLine($"[LoadSettings] Error: {ex.Message}"); }
        _settingsBaseline.Clear();
        _settingsBaseline["Theme"] = ThemeName(_theme);
        _settingsBaseline["Wrap"] = _wrap;
        _settingsBaseline["Spell"] = _spellCheck;
        _settingsBaseline["AutoCorrect"] = _autoCorrect;
        _settingsBaseline["ShowStatus"] = _showStatus;
        _settingsBaseline["Session"] = _sessionRestore;
        _settingsBaseline["LmEndpoint"] = _lmEndpoint;
        _settingsBaseline["LmModel"] = _lmModel;
        _settingsBaseline["PageSize"] = _pageSizeName;
        _settingsBaseline["PageLandscape"] = _pageLandscape;
        _settingsBaseline["PageMarginCm"] = _pageMarginCm;
    }

    private static string ThemeName(ElementTheme theme) => theme switch
    {
        ElementTheme.Light => "Light",
        ElementTheme.Dark => "Dark",
        _ => "System",
    };

    private void SaveSettings()
    {
        try
        {
            void Persist(string key, object value)
            {
                if (_settingsBaseline.TryGetValue(key, out var old) && Equals(old, value)) return;
                SettingsStore.Set(key, value);
                _settingsBaseline[key] = value;
            }
            Persist("Theme", ThemeName(_theme));
            Persist("Wrap", _wrap);
            Persist("Spell", _spellCheck);
            Persist("AutoCorrect", _autoCorrect);
            Persist("ShowStatus", _showStatus);
            Persist("Session", _sessionRestore);
            Persist("LmEndpoint", _lmEndpoint);
            Persist("LmModel", _lmModel);
            Persist("PageSize", _pageSizeName);
            Persist("PageLandscape", _pageLandscape);
            Persist("PageMarginCm", _pageMarginCm);
        }
        catch (Exception ex) { Debug.WriteLine($"[SaveSettings] Warning: {ex.Message}"); }
    }

    private void ApplyTheme()
    {
        if (RootGrid == null) return;
        RootGrid.RequestedTheme = _theme;
        ApplyTitleBarTheme();
        // Recrear el backdrop para que Mica adopte la variante clara/oscura.
        ReattachBackdrop();

        foreach (var tab in _tabs)
            ApplyEditorTheme(tab);
    }

    private void ReattachBackdrop()
    {
        if (!_micaApplied) return;
        try
        {
            SystemBackdrop = null;
            SystemBackdrop = new MicaBackdrop();
        }
        catch { }
    }

    private void StartBackdropWatch()
    {
        if (_backdropChecked) return;
        if (_backdropWatch == null)
        {
            _backdropWatch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            _backdropWatch.Tick += (_, _) =>
            {
                if (_backdropChecked)
                {
                    _backdropWatch?.Stop();
                    return;
                }
                MaybeHealBackdrop();
            };
        }
        _backdropWatch.Start();
    }

    private void MaybeHealBackdrop()
    {
        if (_backdropChecked || _healing || _settingsOpen) return;
        var solid = ProbeBackdropSolid();
        if (solid == null)
        {
            if (++_backdropProbeMisses > 40) _backdropWatch?.Stop();
            return;
        }
        _backdropProbeMisses = 0;
        _backdropChecked = true;
        _backdropWatch?.Stop();
        if (solid == true) HealBackdropOnce();
    }

    private bool? ProbeBackdropSolid()
    {
        try
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            if (GetForegroundWindow() != hwnd) return null;
            if (!GetWindowRect(hwnd, out var rect)) return null;
            int x = rect.Left + (rect.Right - rect.Left) / 2;
            int y = rect.Top + 16;
            IntPtr hdc = GetDC(IntPtr.Zero);
            if (hdc == IntPtr.Zero) return null;
            uint px = GetPixel(hdc, x, y);
            ReleaseDC(IntPtr.Zero, hdc);
            if (px == 0xFFFFFFFF) return null;
            int r = (int)(px & 0xFF);
            int g = (int)((px >> 8) & 0xFF);
            int b = (int)((px >> 16) & 0xFF);
            bool dark = IsDarkTheme();
            return dark
                ? (Math.Abs(r - 32) <= 2 && Math.Abs(g - 32) <= 2 && Math.Abs(b - 32) <= 2)
                : (Math.Abs(r - 243) <= 2 && Math.Abs(g - 243) <= 2 && Math.Abs(b - 243) <= 2);
        }
        catch { return null; }
    }

    private void HealBackdropOnce()
    {
        if (_healing || !_micaApplied) return;
        _healing = true;
        bool dark = IsDarkTheme();

        // Con la ventana oculta, el cambio de tema no produce destello y el
        // material se recrea en el estado inactivo (donde sí se recupera).
        try { AppWindow.Hide(); } catch { }
        RootGrid.RequestedTheme = dark ? ElementTheme.Light : ElementTheme.Dark;
        ApplyTitleBarTheme();
        var restore = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        restore.Tick += (_, _) =>
        {
            restore.Stop();
            RootGrid.RequestedTheme = _theme;
            ApplyTitleBarTheme();
            ReattachBackdrop();
            var finish = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
            finish.Tick += (_, _) =>
            {
                finish.Stop();
                try
                {
                    if (GetForegroundWindow() == WindowNative.GetWindowHandle(this))
                        Activate();
                    else
                        AppWindow.Show(false);
                }
                catch { }
                _healing = false;
            };
            finish.Start();
        };
        restore.Start();
    }

    private bool IsDarkTheme()
    {
        if (_theme == ElementTheme.Dark) return true;
        if (_theme == ElementTheme.Light) return false;
        return Application.Current.RequestedTheme == ApplicationTheme.Dark;
    }

    private void ApplyTitleBarTheme()
    {
        bool dark = IsDarkTheme();
        try
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            int flag = dark ? 1 : 0;
            DwmSetWindowAttribute(hwnd, 20, ref flag, sizeof(int));
        }
        catch { }
        try
        {
            var tb = AppWindow.TitleBar;
            var fg = dark ? Windows.UI.Color.FromArgb(255, 255, 255, 255)
                          : Windows.UI.Color.FromArgb(255, 26, 26, 26);
            var hoverBg = dark ? Windows.UI.Color.FromArgb(40, 255, 255, 255)
                               : Windows.UI.Color.FromArgb(28, 0, 0, 0);
            var pressedBg = dark ? Windows.UI.Color.FromArgb(72, 255, 255, 255)
                                 : Windows.UI.Color.FromArgb(48, 0, 0, 0);
            var transparent = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            tb.ButtonForegroundColor = fg;
            tb.ButtonBackgroundColor = transparent;
            tb.ButtonHoverForegroundColor = fg;
            tb.ButtonHoverBackgroundColor = hoverBg;
            tb.ButtonPressedForegroundColor = fg;
            tb.ButtonPressedBackgroundColor = pressedBg;
            tb.ButtonInactiveForegroundColor = Windows.UI.Color.FromArgb(150, fg.R, fg.G, fg.B);
            tb.ButtonInactiveBackgroundColor = transparent;
        }
        catch { }
    }

    private void ApplyEditorTheme(DocumentTab tab)
    {
        bool dark = IsDarkTheme();
        var bg = dark ? Windows.UI.Color.FromArgb(255, 32, 32, 32) : Windows.UI.Color.FromArgb(255, 255, 255, 255);
        var fg = dark ? Windows.UI.Color.FromArgb(255, 240, 240, 240) : Windows.UI.Color.FromArgb(255, 20, 20, 20);
        tab.Host.Background = new SolidColorBrush(bg);
        tab.Editor.Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0));
        tab.Editor.Foreground = new SolidColorBrush(fg);
        tab.Editor.FontSize = tab.FontSize;
        tab.Editor.FontFamily = new FontFamily(tab.FontFamilyName);
        try
        {
            var fmt = tab.Editor.Document.GetDefaultCharacterFormat();
            fmt.Name = tab.FontFamilyName;
            fmt.Size = (float)tab.FontSize;
            fmt.ForegroundColor = fg;
            tab.Editor.Document.SetDefaultCharacterFormat(fmt);
        }
        catch { }
        ApplySelectionAccent(tab);
    }

    private void ApplySelectionAccent(DocumentTab tab)
    {
        try
        {
            var accent = new Windows.UI.ViewManagement.UISettings().GetColorValue(
                Windows.UI.ViewManagement.UIColorType.Accent);
            tab.Editor.SelectionHighlightColor = new SolidColorBrush(
                Windows.UI.Color.FromArgb(200, accent.R, accent.G, accent.B));
        }
        catch { }
    }

    private void SetTabFontSize(DocumentTab tab, double size, bool resizeText)
    {
        size = Math.Clamp(size, 8, 48);
        tab.FontSize = size;
        try { tab.Editor.FontSize = size; } catch { }
        try
        {
            var doc = tab.Editor.Document;
            var fmt = doc.GetDefaultCharacterFormat();
            fmt.Name = tab.FontFamilyName;
            fmt.Size = (float)size;
            doc.SetDefaultCharacterFormat(fmt);
            tab.Editor.FontFamily = new FontFamily(tab.FontFamilyName);
            if (resizeText)
            {
                doc.GetText(TextGetOptions.None, out var text);
                if (!string.IsNullOrEmpty(text))
                    doc.GetRange(0, text.Length).CharacterFormat.Size = (float)size;
            }
        }
        catch { }
        try
        {
            ToolTipService.SetToolTip(FontIncreaseButton, $"Aumentar tamaño de fuente (actual: {size:0} pt)");
            ToolTipService.SetToolTip(FontDecreaseButton, $"Disminuir tamaño de fuente (actual: {size:0} pt)");
        }
        catch { }
    }

    private void StepFontSize(DocumentTab? tab, double delta)
    {
        if (tab == null) return;
        var size = Math.Clamp(tab.FontSize + delta, 8, 48);
        if (Math.Abs(size - tab.FontSize) < 0.01) return;
        SetTabFontSize(tab, size, true);
    }

    private void FontIncrease_Click(object sender, RoutedEventArgs e) => StepFontSize(_active, 2);
    private void FontDecrease_Click(object sender, RoutedEventArgs e) => StepFontSize(_active, -2);

    private void FontIncreaseAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { StepFontSize(_active, 2); args.Handled = true; }

    private void FontDecreaseAccelerator(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    { StepFontSize(_active, -2); args.Handled = true; }

    private void ThemeLight_Click(object sender, RoutedEventArgs e) { _theme = ElementTheme.Light; ApplyTheme(); SaveSettings(); }
    private void ThemeDark_Click(object sender, RoutedEventArgs e) { _theme = ElementTheme.Dark; ApplyTheme(); SaveSettings(); }
    private void ThemeSystem_Click(object sender, RoutedEventArgs e) { _theme = ElementTheme.Default; ApplyTheme(); SaveSettings(); }

    private void StatusBar_Click(object sender, RoutedEventArgs e)
    {
        _showStatus = !_showStatus;
        StatusBar.Visibility = _showStatus ? Visibility.Visible : Visibility.Collapsed;
        SaveSettings();
        UpdateStatus();
    }

    private void Wrap_Click(object sender, RoutedEventArgs e)
    {
        _wrap = !_wrap;
        foreach (var tab in _tabs)
            tab.Editor.TextWrapping = _wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        SaveSettings();
    }

    private async void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (_settingsOpen) return;
        IntPtr owner = WindowNative.GetWindowHandle(this);
        _settingsOpen = true;
        try
        {
            var settings = new SettingsWindow(_theme, _wrap, _spellCheck, _autoCorrect,
                _showStatus, _sessionRestore, _lmEndpoint, _lmModel, owner);
            if (!await settings.ShowAsync()) return;

            _theme = settings.Theme;
            _wrap = settings.Wrap;
            _spellCheck = settings.Spell;
            _autoCorrect = settings.AutoCorrect;
            _showStatus = settings.ShowStatus;
            _sessionRestore = settings.Session;
            _lmEndpoint = settings.Endpoint;
            _lmModel = settings.Model;

            ApplyTheme();
            StatusBar.Visibility = _showStatus ? Visibility.Visible : Visibility.Collapsed;
            foreach (var tab in _tabs)
            {
                tab.Editor.TextWrapping = _wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
                tab.Editor.IsSpellCheckEnabled = _spellCheck;
            }
            SaveSettings();
            UpdateStatus();
        }
        finally
        {
            _settingsOpen = false;
            StartBackdropWatch();
        }
    }

    /* ---------------- Writing tools ---------------- */

    private async void Writing_Click(object sender, RoutedEventArgs e)
    {
        if (_active == null) return;
        var editor = _active.Editor;
        _writingStart = editor.Document.Selection.StartPosition;
        _writingEnd = editor.Document.Selection.EndPosition;
        string source;
        if (_writingEnd > _writingStart)
            editor.Document.GetRange(_writingStart, _writingEnd).GetText(TextGetOptions.None, out source);
        else
            editor.Document.GetText(TextGetOptions.None, out source);

        var combo = new ComboBox
        {
            Header = "Acción",
            ItemsSource = new[] { "Reescribir", "Resumir", "Corregir ortografía y gramática", "Hacer más formal", "Traducir al inglés" },
            SelectedIndex = 0,
        };
        var resultBox = new TextBox
        {
            Header = "Resultado",
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            IsReadOnly = true,
            Height = 280,
        };
        var progress = new ProgressRing { IsActive = false, Width = 20, Height = 20, HorizontalAlignment = HorizontalAlignment.Left };
        var generate = new Button { Content = "Generar" };
        var replace = new Button { Content = "Reemplazar selección" };
        var insert = new Button { Content = "Insertar" };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(generate);
        buttons.Children.Add(replace);
        buttons.Children.Add(insert);
        var panel = new StackPanel { Spacing = 8, Width = 520 };
        panel.Children.Add(combo);
        panel.Children.Add(progress);
        panel.Children.Add(resultBox);
        panel.Children.Add(buttons);

        generate.Click += async (_, _) =>
        {
            if (generate.IsEnabled == false) return;
            generate.IsEnabled = false;
            progress.IsActive = true;
            resultBox.Text = "Generando...";
            string selected = source;
            if (_writingEnd > _writingStart)
                editor.Document.GetRange(_writingStart, _writingEnd).GetText(TextGetOptions.None, out selected);
            var action = combo.SelectedIndex switch
            {
                1 => "Resume el siguiente texto en pocas líneas",
                2 => "Corrige la ortografía y la gramática del siguiente texto",
                3 => "Haz más formal el siguiente texto",
                4 => "Traduce al inglés el siguiente texto",
                _ => "Reescribe el siguiente texto manteniendo el significado",
            };
            try
            {
                resultBox.Text = await GenerateWritingAsync($"{action}:\n\n{selected}");
            }
            catch (Exception ex)
            {
                resultBox.Text = $"No se pudo conectar con LM Studio.\n{ex.Message}";
            }
            finally
            {
                progress.IsActive = false;
                generate.IsEnabled = true;
            }
        };
        replace.Click += (_, _) =>
        {
            if (string.IsNullOrEmpty(resultBox.Text) || resultBox.Text == "Generando...") return;
            if (_writingEnd > _writingStart)
                editor.Document.Selection.SetRange(_writingStart, _writingEnd);
            editor.Document.Selection.SetText(TextSetOptions.None, resultBox.Text);
            editor.Focus(FocusState.Programmatic);
            _active.Modified = true;
            UpdateTitle();
        };
        insert.Click += (_, _) =>
        {
            if (string.IsNullOrEmpty(resultBox.Text) || resultBox.Text == "Generando...") return;
            editor.Document.Selection.SetText(TextSetOptions.None, resultBox.Text);
            editor.Focus(FocusState.Programmatic);
            _active.Modified = true;
            UpdateTitle();
        };

        var dialog = new ContentDialog
        {
            Title = "Herramientas de escritura",
            Content = panel,
            CloseButtonText = "Cerrar",
            XamlRoot = RootGrid.XamlRoot,
            RequestedTheme = RootGrid.RequestedTheme,
        };
        await ShowDialogAsync(dialog);
    }

    private async Task<string> GenerateWritingAsync(string prompt)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
        var endpoint = _lmEndpoint.TrimEnd('/') + "/v1/chat/completions";
        var payload = new
        {
            model = string.IsNullOrWhiteSpace(_lmModel) ? "local-model" : _lmModel,
            messages = new object[]
            {
                new { role = "system", content = "Eres un asistente de edición de texto. Responde solo con el texto resultante, sin explicaciones." },
                new { role = "user", content = prompt },
            },
            temperature = 0.3,
        };
        var json = JsonSerializer.Serialize(payload);
        using var response = await client.PostAsync(endpoint, new StringContent(json, Encoding.UTF8, "application/json"));
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(body);
        return doc.RootElement.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString() ?? "";
    }

    /* ---------------- Autocorrection ---------------- */

    private void AutoTimer_Tick(object? sender, object e)
    {
        _autoTimer?.Stop();
        if (!_autoCorrect || _correcting || _active == null) return;
        var editor = _active.Editor;
        if (editor.FocusState == FocusState.Unfocused) return;
        editor.Document.GetText(TextGetOptions.None, out var text);
        if (string.IsNullOrEmpty(text)) return;
        _correcting = true;
        try
        {
            if (char.IsLower(text[0]))
            {
                editor.Document.GetRange(0, 1).SetText(TextSetOptions.None, char.ToUpperInvariant(text[0]).ToString());
                text = char.ToUpperInvariant(text[0]) + text[1..];
            }
            int caret = editor.Document.Selection.StartPosition;
            if (caret >= 2 && caret <= text.Length && text[caret - 1] == ' ' && text[caret - 2] == ' ')
            {
                editor.Document.GetRange(caret - 2, caret - 1).SetText(TextSetOptions.None, "");
                text = text.Remove(caret - 2, 1);
                caret--;
            }
            if (caret >= 2 && caret <= text.Length && text[caret - 2] == ' ' &&
                ",.;:!?".Contains(text[caret - 1]))
            {
                editor.Document.GetRange(caret - 2, caret - 1).SetText(TextSetOptions.None, "");
                text = text.Remove(caret - 2, 1);
                caret--;
            }
            if (caret >= 1 && caret <= text.Length && " .,;:!?\n".Contains(text[caret - 1]))
            {
                int end = caret - 1;
                int start = end;
                while (start > 0 && (char.IsLetter(text[start - 1]) || text[start - 1] == '\'')) start--;
                if (start < end && end - start < 64)
                {
                    var word = text[start..end];
                    var replacement = word.ToLowerInvariant() switch
                    {
                        "q" => "que",
                        "xq" => "porque",
                        "porq" => "porque",
                        "d" => "de",
                        "tmb" => "también",
                        "tambien" => "también",
                        _ => null,
                    };
                    if (replacement != null)
                    {
                        editor.Document.GetRange(start, end).SetText(TextSetOptions.None, replacement);
                        text = text[..start] + replacement + text[end..];
                        caret = start + replacement.Length + 1;
                    }
                }
            }
            editor.Document.Selection.SetRange(Math.Min(caret, text.Length), Math.Min(caret, text.Length));
        }
        finally
        {
            _correcting = false;
        }
    }

    /* ---------------- Session ---------------- */

    private static string SessionPath => Path.Combine(AppEnvironment.DataDirectory, "session.json");

    private void LoadSession()
    {
        if (_sessionDisabled || !_sessionRestore) return;
        try
        {
            if (!File.Exists(SessionPath)) return;
            var json = File.ReadAllText(SessionPath);
            var data = JsonSerializer.Deserialize<SessionData>(json);
            if (data?.Tabs == null || data.Tabs.Count == 0) return;
            foreach (var item in data.Tabs)
            {
                AddTab(null, item.Text, item.Modified, item.IsRtf);
                var tab = _tabs[^1];
                tab.Path = item.Path;
                tab.Name = string.IsNullOrEmpty(item.Path) ? "Sin titulo" : Path.GetFileName(item.Path);
                tab.Item.Header = tab.Name + (tab.Modified ? " *" : "");
                tab.FontFamilyName = string.IsNullOrEmpty(item.FontFamilyName) ? "Consolas" : item.FontFamilyName;
                ApplyTabFont(tab, item.FontSize >= 8 ? item.FontSize : 14);
            }
            if (data.Selected >= 0 && data.Selected < _tabs.Count)
            {
                Tabs.SelectedItem = _tabs[data.Selected].Item;
                _active = _tabs[data.Selected];
            }
        }
        catch (Exception ex) { Debug.WriteLine($"[LoadSession] Error: {ex.Message}"); }
    }

    private void SaveSession()
    {
        if (_sessionDisabled || !_sessionRestore) return;
        try
        {
            var data = new SessionData { Selected = _tabs.IndexOf(_active!) };
            foreach (var tab in _tabs)
            {
                tab.Editor.Document.GetText(tab.IsRtf ? TextGetOptions.FormatRtf : TextGetOptions.None, out var text);
                data.Tabs.Add(new SessionTab
                {
                    Path = tab.Path,
                    Text = text,
                    Modified = tab.Modified,
                    IsRtf = tab.IsRtf,
                    FontSize = tab.FontSize,
                    FontFamilyName = tab.FontFamilyName,
                });
            }
            File.WriteAllText(SessionPath, JsonSerializer.Serialize(data));
        }
        catch (Exception ex) { Debug.WriteLine($"[SaveSession] Error: {ex.Message}"); }
    }
}





















