using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace RFMacroIsland;

public partial class MainWindow : Window
{
    public AppSettings S { get; } = SettingsStore.Load();
    public List<Slot> Slots { get; } = Enumerable.Range(0, 11).Select(i => new Slot { Number = i }).ToList();
    private readonly GameWindowService _games = new();
    private readonly MacroEngine _engine = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1.5) };
    private nint _hwnd;

    public MainWindow()
    {
        InitializeComponent();
        RefreshWindows();
        DataContext = new { S, Slots };
        Left = Math.Clamp(S.Left, SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100);
        Top = Math.Clamp(S.Top, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 100);
        ApplyAccent();
        S.PropertyChanged += (_, _) => Topmost = S.Compact || S.Topmost;
        _engine.Faulted += (m, reason) => Dispatcher.BeginInvoke(() => { m.IsRunning = false; m.Status = reason; });
        _timer.Tick += (_, _) => { RefreshWindows(); SettingsStore.Save(S); };
        _timer.Start();
        Loaded += (_, _) => Fade(Root.Child);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(_hwnd)!.AddHook(Hook);
        if (!Native.RegisterHotKey(_hwnd, 1, 0x2 | 0x4 | 0x4000, 0x7B))
            HotkeyText.Text = "Ctrl+Shift+F12 занято другой программой";
        ApplyCompact();
    }

    private nint Hook(nint h, int msg, nint w, nint l, ref bool handled)
    {
        if (msg == 0x312 && w == 1) { StopEverything(); handled = true; }
        return 0;
    }

    private void RefreshWindows()
    {
        _games.Refresh(S.ProcessFilter);
        Slots[0].Label = "Окно не выбрано";
        for (var i = 1; i < Slots.Count; i++)
        {
            var w = _games.ByNumber(i);
            Slots[i].Label = w == null ? $"RF Online #{i} (нет)" : $"RF Online #{i} · PID {w.Pid}";
        }
        WindowsText.Text = _games.Windows.Count == 0
            ? "Игра не найдена. Запустите RF Online или укажите имя процесса в настройках."
            : string.Join("\n", _games.Windows.OrderBy(w => w.Number)
                .Select(w => $"RF Online #{w.Number}: {w.Problem() ?? "окно доступно (проверьте кнопкой «Тест»)"}"));
    }

    private static Macro MacroOf(object sender) => (Macro)((FrameworkElement)sender).DataContext;

    private GameWindow? Target(Macro m)
    {
        var w = _games.ByNumber(m.Target);
        m.Status = w == null ? "Выберите открытое окно игры" : w.Problem() ?? "";
        return m.Status == "" ? w : null;
    }

    private void ToggleMacro(object sender, RoutedEventArgs e)
    {
        var m = MacroOf(sender);
        if (m.IsRunning) { _engine.Stop(m); m.IsRunning = false; return; }
        if (!m.Actions.Any(a => a.Key != 0)) { m.Status = "Добавьте действие с клавишей (✎)"; return; }
        if (Target(m) is not { } w) return;
        m.IsRunning = true;
        _engine.Start(m, w);
    }

    private void StopEverything()
    {
        _engine.StopAll();
        foreach (var m in S.Macros) m.IsRunning = false;
    }
    private void StopAll(object sender, RoutedEventArgs e) => StopEverything();

    private void Expand(object sender, RoutedEventArgs e) { var m = MacroOf(sender); m.IsExpanded = !m.IsExpanded; }

    private void AddAction(object sender, RoutedEventArgs e)
    {
        var m = MacroOf(sender);
        if (m.Actions.Count < 5) m.Actions.Add(new MacroAction());
        else m.Status = "Не больше 5 действий";
    }

    private void RemoveAction(object sender, RoutedEventArgs e)
    {
        var a = (MacroAction)((FrameworkElement)sender).DataContext;
        foreach (var m in S.Macros) m.Actions.Remove(a);
    }

    private void CaptureKey(object sender, KeyEventArgs e)
    {
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        // Модификаторы через сообщения окну надёжно не передаются.
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;
        var vk = KeyInterop.VirtualKeyFromKey(key);
        if (vk != 0) ((MacroAction)((FrameworkElement)sender).DataContext).Key = vk;
    }

    private async void TestKey(object sender, RoutedEventArgs e)
    {
        var a = (MacroAction)((FrameworkElement)sender).DataContext;
        var m = S.Macros.First(x => x.Actions.Contains(a));
        if (a.Key == 0 || Target(m) is not { } w) return;
        try { await _engine.Press(w, a.Key); m.Status = "Отправлено. Проверьте реакцию в игре."; }
        catch (InvalidOperationException ex) { m.Status = ex.Message; }
    }

    private void TogglePage(object sender, RoutedEventArgs e)
    {
        var settings = SettingsPage.Visibility != Visibility.Visible;
        SettingsPage.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        MainPage.Visibility = settings ? Visibility.Collapsed : Visibility.Visible;
        NavButton.Content = settings ? "←" : "⚙";
        Fade(settings ? SettingsPage : MainPage);
    }

    private void ToggleCompact(object sender, RoutedEventArgs e) { S.Compact = !S.Compact; ApplyCompact(); }

    private void ApplyCompact()
    {
        Visibility V(bool b) => b ? Visibility.Visible : Visibility.Collapsed;
        CompactPage.Visibility = V(S.Compact);
        MainPage.Visibility = V(!S.Compact);
        SettingsPage.Visibility = Visibility.Collapsed;
        NavButton.Visibility = TitleText.Visibility = HotkeyText.Visibility = V(!S.Compact);
        NavButton.Content = "⚙";
        Width = S.Compact ? 230 : 460;
        Topmost = S.Compact || S.Topmost;
        // WS_EX_NOACTIVATE: клики по плавающей панели не забирают фокус у игры.
        var style = Native.GetWindowLong(_hwnd, -20);
        Native.SetWindowLong(_hwnd, -20, S.Compact ? style | 0x08000000 : style & ~0x08000000);
        Fade(S.Compact ? CompactPage : MainPage);
    }

    private static void Fade(UIElement el) =>
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));

    private void ApplyAccent()
    {
        try { Application.Current.Resources["Accent"] = new SolidColorBrush((Color)ColorConverter.ConvertFromString(S.Accent)); }
        catch (FormatException) { S.Accent = "#F2B84B"; }
    }
    private void PickAccent(object sender, RoutedEventArgs e) { S.Accent = (string)((Button)sender).Tag; ApplyAccent(); }

    private void Drag(object sender, MouseButtonEventArgs e) { if (e.LeftButton == MouseButtonState.Pressed) DragMove(); }
    private void Minimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void CloseApp(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        _timer.Stop();
        _engine.Shutdown();
        if (WindowState == WindowState.Normal) { S.Left = Left; S.Top = Top; }
        SettingsStore.Save(S);
        Native.UnregisterHotKey(_hwnd, 1);
        base.OnClosing(e);
    }
}
