using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using static MoriPlayer.PlayerSettings;

namespace MoriPlayer;

internal sealed class SettingsWindow : Window
{
    private readonly TabControl tabs = new() { Margin = new Thickness(18) };

    public SettingsWindow()
    {
        Width = 650;
        Height = 660;
        MinWidth = 510;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SetResourceReference(BackgroundProperty, "Canvas");
        SetResourceReference(ForegroundProperty, "Ink");
        tabs.SetResourceReference(BackgroundProperty, "Canvas");
        tabs.SetResourceReference(BorderBrushProperty, "BorderTone");
        Content = tabs;
        Rebuild();
    }

    private void Rebuild()
    {
        int selected = Math.Max(0, tabs.SelectedIndex);
        Title = Text("设置 — Mori Player", "Settings — Mori Player");
        tabs.Items.Clear();
        tabs.Items.Add(new TabItem { Header = Text("通用", "General"), Content = GeneralPage() });
        tabs.Items.Add(new TabItem { Header = Text("外观", "Appearance"), Content = AppearancePage() });
        tabs.Items.Add(new TabItem { Header = Text("快捷键与操作", "Shortcuts & controls"), Content = ShortcutsPage() });
        tabs.Items.Add(new TabItem { Header = Text("关于", "About"), Content = AboutPage() });
        tabs.SelectedIndex = selected;
    }

    private UIElement GeneralPage()
    {
        var page = Page();
        AddHeading(page, Text("语言", "Language"));
        AddChoice(page, Text("界面语言", "Interface language"), [Text("跟随系统", "System"), "中文", "English"],
            Array.IndexOf(new[] { "System", "中文", "English" }, Current.Language), index =>
            {
                Current.Language = new[] { "System", "中文", "English" }[index];
                NotifyChanged();
                Dispatcher.InvokeAsync(Rebuild);
            });
        AddHeading(page, Text("播放", "Playback"));
        AddNumber(page, Text("快进／快退步长（秒）", "Skip interval (seconds)"), Current.SkipSeconds, 1, 60,
            value => Current.SkipSeconds = value, [5, 10, 15, 30, 60]);
        AddCheck(page, Text("记住播放位置", "Remember playback position"), Current.RememberPosition,
            value => Current.RememberPosition = value);
        AddHeading(page, Text("初始音量", "Initial volume"));
        AddChoice(page, Text("音量策略", "Volume policy"),
            [Text("记住上次音量", "Remember last volume"), Text("固定初始音量", "Fixed initial volume")],
            Current.FixedVolume ? 1 : 0, index =>
            {
                Current.FixedVolume = index == 1;
                NotifyChanged();
                Dispatcher.InvokeAsync(Rebuild);
            });
        if (Current.FixedVolume)
            AddNumber(page, Text("固定初始音量（%）", "Fixed initial volume (%)"), Current.InitialVolume, 0, 100,
                value => Current.InitialVolume = value);
        AddGeneralOptions(page);
        return ScrollPage(page, () =>
        {
            var defaults = new Preferences();
            Current.Language = defaults.Language;
            Current.SkipSeconds = defaults.SkipSeconds;
            Current.RememberPosition = defaults.RememberPosition;
            Current.FixedVolume = defaults.FixedVolume;
            Current.InitialVolume = defaults.InitialVolume;
            RestoreGeneralOptions(defaults);
            NotifyChanged();
            Rebuild();
        });
    }

    private UIElement AppearancePage()
    {
        var page = Page();
        AddHeading(page, Text("主题", "Theme"));
        AddChoice(page, Text("应用外观", "Application appearance"),
            [Text("跟随系统", "System"), Text("深色", "Dark"), Text("浅色", "Light")],
            Array.IndexOf(new[] { "System", "Dark", "Light" }, Current.Theme), index =>
            {
                Current.Theme = new[] { "System", "Dark", "Light" }[index];
                NotifyChanged();
            });
        return ScrollPage(page, () => { Current.Theme = "System"; NotifyChanged(); Rebuild(); });
    }

    private UIElement ShortcutsPage()
    {
        var page = Page();
        AddHeading(page, Text("文件与播放", "Files and playback"));
        AddRow(page, Text("打开文件", "Open file"), Label("Ctrl+O"));
        AddRow(page, Text("播放／暂停", "Play / pause"), Label(Text("空格", "Space")));
        AddRow(page, Text("停止并回到开头", "Stop and rewind"), Label(Text("停止按钮", "Stop button")));
        AddRow(page, Text("拖入文件播放", "Play a dropped file"), Label(Text("拖放到播放器", "Drop onto player")));
        AddRow(page, Text("最大化／还原", "Maximize / restore"), Label(Text("双击画面", "Double-click video")));
        AddRow(page, Text("切换全屏／退出全屏", "Toggle / exit fullscreen"), Label("F11 / Esc"));
        AddHeading(page, Text("跳转与音量", "Seeking and volume"));
        AddRow(page, Text($"快退／快进 {Current.SkipSeconds} 秒", $"Skip back / forward {Current.SkipSeconds} s"), Label("← / →"));
        AddRow(page, Text("增大／减小音量", "Raise / lower volume"), Label("↑ / ↓"));
        AddRow(page, Text("跳转到指定时间", "Jump to a time"), Label(Text("点击或拖动进度条", "Click or drag the timeline")));
        AddShortcutOptions(page);
        return ScrollPage(page);
    }

    public void RefreshShortcuts()
    {
        if (tabs.Items[2] is TabItem shortcuts)
            shortcuts.Content = ShortcutsPage();
    }

    private static UIElement AboutPage()
    {
        var page = Page();
        page.HorizontalAlignment = HorizontalAlignment.Center;
        page.VerticalAlignment = VerticalAlignment.Center;
        page.Children.Add(new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/Assets/Mori.png")),
            Width = 96, Height = 96, Margin = new Thickness(0, 0, 0, 14)
        });
        using var stream = typeof(SettingsWindow).Assembly.GetManifestResourceStream("MoriPlayer.BuildVersion.txt");
        using var reader = stream is null ? null : new StreamReader(stream);
        string revision = reader?.ReadToEnd().Trim() ?? "unknown";
        string version = typeof(SettingsWindow).Assembly.GetName().Version?.ToString(3) ?? "0.9.0";
        page.Children.Add(Label("Mori Player", 28));
        page.Children.Add(Label($"{version} ({revision})", 15));
        page.Children.Add(Label("Powered by Stone Wang"));
        foreach (var label in page.Children.OfType<TextBlock>())
        {
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.Margin = new Thickness(0, 5, 0, 5);
        }
        return page;
    }

    private static StackPanel Page() => new() { Margin = new Thickness(18) };

    private static TextBlock Label(string text, int size = 14)
    {
        var label = new TextBlock { Text = text, FontSize = size, TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        return label;
    }

    private static void AddHeading(Panel page, string title)
    {
        var label = Label(title, 16);
        label.FontWeight = FontWeights.SemiBold;
        label.Margin = new Thickness(0, 15, 0, 5);
        page.Children.Add(label);
    }

    private static void AddRow(Panel page, string title, UIElement control)
    {
        var row = new Grid();
        row.SetResourceReference(Panel.BackgroundProperty, "Panel");
        row.Margin = new Thickness(0, 1, 0, 1);
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var label = Label(title);
        label.Margin = new Thickness(12, 9, 12, 9);
        row.Children.Add(label);
        if (control is FrameworkElement element)
            element.Margin = new Thickness(10, 7, 12, 7);
        System.Windows.Automation.AutomationProperties.SetName(control, title);
        Grid.SetColumn(control, 1);
        row.Children.Add(control);
        page.Children.Add(row);
    }

    private static void AddChoice(Panel page, string title, string[] options, int index, Action<int> change)
    {
        var choice = new ComboBox { ItemsSource = options, SelectedIndex = Math.Max(0, index), MinWidth = 145 };
        choice.SelectionChanged += (_, _) => { if (choice.SelectedIndex >= 0) change(choice.SelectedIndex); };
        AddRow(page, title, choice);
    }

    private static void AddCheck(Panel page, string title, bool value, Action<bool> change)
    {
        var check = new CheckBox { IsChecked = value, VerticalAlignment = VerticalAlignment.Center };
        void Update() { change(check.IsChecked == true); NotifyChanged(); }
        check.Checked += (_, _) => Update();
        check.Unchecked += (_, _) => Update();
        AddRow(page, title, check);
    }

    private static void AddNumber(Panel page, string title, int value, int min, int max, Action<int> change,
        int[]? presets = null)
    {
        var number = new TextBox { Text = value.ToString(), Width = 54, HorizontalContentAlignment = HorizontalAlignment.Right };
        void Apply(int next)
        {
            value = Math.Clamp(next, min, max);
            number.Text = value.ToString();
            change(value);
            NotifyChanged();
        }
        void Commit() => Apply(int.TryParse(number.Text, out int next) ? next : value);
        number.LostKeyboardFocus += (_, _) => Commit();
        number.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) { Commit(); e.Handled = true; }
        };
        AddRow(page, title, number);
        if (presets is null)
            return;
        var buttons = new WrapPanel { Margin = new Thickness(0, 4, 0, 7) };
        foreach (int preset in presets)
        {
            var button = new Button { Content = preset.ToString(), Padding = new Thickness(10, 3, 10, 3),
                Margin = new Thickness(0, 0, 5, 0) };
            button.Click += (_, _) => Apply(preset);
            buttons.Children.Add(button);
        }
        page.Children.Add(buttons);
    }

    private static DockPanel ScrollPage(Panel page, Action? reset = null)
    {
        var dock = new DockPanel();
        if (reset is not null)
        {
            var button = new Button { Content = Text("恢复本页默认值", "Restore page defaults"),
                HorizontalAlignment = HorizontalAlignment.Right, Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(18, 7, 18, 12) };
            button.Click += (_, _) => reset();
            DockPanel.SetDock(button, Dock.Bottom);
            dock.Children.Add(button);
        }
        dock.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        return dock;
    }

    private void AddGeneralOptions(Panel page)
    {
        AddHeading(page, Text("窗口", "Windows"));
        AddChoice(page, Text("播放器初始大小", "Initial player size"),
            [Text("智能适配屏幕", "Fit to screen"), Text("记住上次窗口大小", "Remember last size"), Text("原始尺寸", "Original size")],
            Array.IndexOf(new[] { "Fit", "Remember", "Original" }, Current.InitialSize), index =>
            {
                Current.InitialSize = new[] { "Fit", "Remember", "Original" }[index];
                NotifyChanged();
            });
        AddCheck(page, Text("关闭最后一个播放窗口时退出应用", "Exit when the last player window closes"),
            Current.ExitWithLastWindow, value => Current.ExitWithLastWindow = value);
        AddCheck(page, Text("允许多个播放窗口", "Allow multiple player windows"),
            Current.MultipleWindows, value => Current.MultipleWindows = value);
        AddHeading(page, Text("鼠标操作", "Mouse controls"));
        AddNumber(page, Text("画面双击间隔（毫秒）", "Video double-click interval (ms)"),
            Current.DoubleClickMilliseconds, 100, 500, value => Current.DoubleClickMilliseconds = value);
        AddCheck(page, Text("首次点击仅激活窗口", "First click only activates the window"),
            Current.ActivateOnFirstClick, value => Current.ActivateOnFirstClick = value);
        AddCheck(page, Text("反转滚轮音量方向", "Reverse wheel volume direction"),
            Current.ReverseWheel, value => Current.ReverseWheel = value);
        AddHeading(page, Text("自动隐藏", "Auto-hide"));
        AddRow(page, Text("播放／暂停与倍速提示", "Playback and speed indicators"), Label(Text("显示 1 秒", "1 second")));
        AddRow(page, Text("全屏控制栏", "Fullscreen controls"), Label(Text("鼠标移动后显示 2 秒", "2 seconds after mouse movement")));
    }

    private void RestoreGeneralOptions(Preferences defaults)
    {
        Current.DoubleClickMilliseconds = defaults.DoubleClickMilliseconds;
        Current.ActivateOnFirstClick = defaults.ActivateOnFirstClick;
        Current.ReverseWheel = defaults.ReverseWheel;
        Current.InitialSize = defaults.InitialSize;
        Current.ExitWithLastWindow = defaults.ExitWithLastWindow;
        Current.MultipleWindows = defaults.MultipleWindows;
    }

    private void AddShortcutOptions(Panel page)
    {
        AddRow(page, Text("移动窗口", "Move window"), Label(Text("拖动画面", "Drag video")));
        AddRow(page, Text("窗口置顶", "Always on top"), Label(Text("播放器右键菜单", "Player context menu")));
        if (Current.MultipleWindows)
            AddRow(page, Text("新建播放窗口", "New player window"), Label("Ctrl+N"));
        AddRow(page, Text("调整音量", "Adjust volume"), Label(Text("画面上滚动鼠标滚轮", "Scroll over video")));
        AddHeading(page, Text("播放速度", "Playback speed"));
        AddRow(page, Text("加速 0.25×", "Speed up 0.25×"), Label("A"));
        AddRow(page, Text("减速 0.25×", "Slow down 0.25×"), Label("S"));
    }
}
