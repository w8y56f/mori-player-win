using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using static MoriPlayer.PlayerSettings;

namespace MoriPlayer;

internal sealed class SettingsWindow : Window
{
    private readonly TabControl tabs = new() { Margin = new Thickness(18) };
    private readonly TabItem general = new();
    private readonly TabItem appearance = new();
    private readonly TabItem shortcuts = new();
    private readonly TabItem associations = new();
    private readonly TabItem about = new();
    private Action? refreshAssociations;
    private readonly HashSet<string> selectedExtensions = new(StringComparer.OrdinalIgnoreCase);
    private bool rebuildQueued;
    private bool updatingPages;
    private bool shortcutsQueued;

    public SettingsWindow()
    {
        Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/Mori.ico"));
        Width = 650;
        Height = 660;
        MinWidth = 510;
        MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SourceInitialized += (_, _) =>
        {
            // Avoid incomplete repaints on virtual display adapters; only this dialog uses software rendering.
            if (PresentationSource.FromVisual(this) is HwndSource { CompositionTarget: { } target })
                target.RenderMode = RenderMode.SoftwareOnly;
            ApplyTitleBar(this);
        };
        Activated += (_, _) => { ApplyTitleBar(this); RefreshVisibleAssociations(); };
        Deactivated += (_, _) => ApplyTitleBar(this);
        SetResourceReference(BackgroundProperty, "Canvas");
        SetResourceReference(ForegroundProperty, "Ink");
        tabs.SetResourceReference(BackgroundProperty, "Canvas");
        tabs.SetResourceReference(BorderBrushProperty, "BorderTone");
        Rebuild();
        foreach (var tab in new[] { general, appearance, shortcuts, associations, about })
            tabs.Items.Add(tab);
        tabs.SelectionChanged += (_, e) => { if (e.Source == tabs) RefreshVisibleAssociations(); };
        tabs.SelectedIndex = 0;
        Content = tabs;
    }

    private void Rebuild()
    {
        Title = Text("设置 - Mori Player", "Settings - Mori Player");
        updatingPages = true;
        try
        {
            SetPage(general, Text("通用", "General"), GeneralPage());
            SetPage(appearance, Text("外观", "Appearance"), AppearancePage());
            SetPage(shortcuts, Text("快捷键与操作", "Shortcuts & controls"), ShortcutsPage());
            SetPage(associations, Text("文件关联", "File associations"), AssociationsPage());
            SetPage(about, Text("关于", "About"), AboutPage());
        }
        finally { updatingPages = false; }
    }

    private void RefreshVisibleAssociations()
    {
        if (tabs.SelectedItem == associations)
            refreshAssociations?.Invoke();
    }

    private UIElement AssociationsPage()
    {
        var page = Page();
        var notice = Label(Text("将在 Windows 设置中确认默认播放器。", "Confirm the default player in Windows Settings."));
        page.Children.Add(notice);
        var actions = new WrapPanel { Margin = new Thickness(0, 10, 0, 4) };
        page.Children.Add(actions);
        Button ActionButton(string title)
        {
            var button = new Button { Content = title, Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(0, 0, 6, 4) };
            actions.Children.Add(button);
            return button;
        }

        var all = ActionButton(Text("全选", "Select all"));
        var none = ActionButton(Text("取消全选", "Clear selection"));
        var register = ActionButton(Text("关联…", "Associate…"));
        var refresh = ActionButton(Text("刷新", "Refresh"));
        var status = Label("");
        page.Children.Add(status);
        AddHeading(page, Text("扩展名／当前默认播放器", "Extension / Current default player"));
        var rows = new List<(string Extension, CheckBox Check, TextBlock Default)>();
        void UpdateButtons()
        {
            int count = selectedExtensions.Count;
            all.IsEnabled = count < FileAssociations.VideoExtensions.Count;
            none.IsEnabled = register.IsEnabled = count > 0;
        }
        foreach (string extension in FileAssociations.VideoExtensions)
        {
            var check = new CheckBox { Content = extension, IsChecked = selectedExtensions.Contains(extension),
                VerticalAlignment = VerticalAlignment.Center };
            check.SetResourceReference(ForegroundProperty, "Ink");
            var name = Label("");
            var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
            row.SetResourceReference(Panel.BackgroundProperty, "Panel");
            check.Margin = name.Margin = new Thickness(12, 8, 12, 8);
            DockPanel.SetDock(check, Dock.Left);
            DockPanel.SetDock(name, Dock.Right);
            row.LastChildFill = false;
            row.Children.Add(check);
            row.Children.Add(name);
            page.Children.Add(row);
            rows.Add((extension, check, name));
            check.Checked += (_, _) => { selectedExtensions.Add(extension); UpdateButtons(); };
            check.Unchecked += (_, _) => { selectedExtensions.Remove(extension); UpdateButtons(); };
        }
        void LoadDefaults()
        {
            foreach (var row in rows)
                row.Default.Text = FileAssociations.DefaultPlayer(row.Extension);
        }
        refreshAssociations = LoadDefaults;
        all.Click += (_, _) => { foreach (var row in rows) row.Check.IsChecked = true; };
        none.Click += (_, _) => { foreach (var row in rows) row.Check.IsChecked = false; };
        refresh.Click += (_, _) => LoadDefaults();
        register.Click += (_, _) =>
        {
            try
            {
                status.Text = FileAssociations.RegisterAndOpenSettings(selectedExtensions)
                    ? Text("请在 Windows 设置里确认要更改的格式。", "Confirm the formats you want to change in Windows Settings.")
                    : Text("请在 Windows 默认应用中搜索 Mori Player。", "Search for Mori Player in Windows Default apps.");
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException
                or System.Security.SecurityException or InvalidOperationException)
            {
                status.Text = Text("无法打开关联设置。", "Could not open association settings.") + " " + error.Message;
            }
        };
        UpdateButtons();
        return ScrollPage(page);
    }

    private static void SetPage(TabItem tab, string header, UIElement page)
    {
        tab.Header = header;
        tab.Content = page;
    }

    private void QueueRebuild()
    {
        if (rebuildQueued)
            return;
        rebuildQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            rebuildQueued = false;
            if (IsLoaded)
                Rebuild();
        });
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
                QueueRebuild();
            });
        AddHeading(page, Text("播放", "Playback"));
        AddHistoryCheck(page);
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
                QueueRebuild();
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
            Current.RememberHistory = defaults.RememberHistory;
            Current.FixedVolume = defaults.FixedVolume;
            Current.InitialVolume = defaults.InitialVolume;
            RestoreGeneralOptions(defaults);
            NotifyChanged();
            QueueRebuild();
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
        return ScrollPage(page, () => { Current.Theme = "System"; NotifyChanged(); QueueRebuild(); });
    }

    private UIElement ShortcutsPage()
    {
        var page = Page();
        AddHeading(page, Text("文件与播放", "Files and playback"));
        AddRow(page, Text("打开文件", "Open file"), Label("Ctrl+O"));
        AddRow(page, Text("播放／暂停", "Play / pause"), Label(Text("空格", "Space")));
        AddRow(page, Text("停止并回到开头", "Stop and rewind"), Label(Text("停止按钮", "Stop button")));
        AddRow(page, Text("拖入文件播放", "Play a dropped file"), Label(Text("拖放到播放器", "Drop onto player")));
        AddRow(page, Text("切换全屏", "Toggle fullscreen"), Label(Text("双击画面", "Double-click video")));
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
        if (updatingPages || shortcutsQueued)
            return;
        shortcutsQueued = true;
        Dispatcher.InvokeAsync(() =>
        {
            shortcutsQueued = false;
            if (IsLoaded && !rebuildQueued)
                shortcuts.Content = ShortcutsPage();
        });
    }

    private UIElement AboutPage()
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
        string version = UpdateService.InstalledVersion.ToString(3);
        page.Children.Add(Label("Mori Player", 28));
        page.Children.Add(Label($"{version} ({revision})", 15));
        page.Children.Add(Label("Powered by Stone Wang"));
        AddCheck(page, Text("自动检查更新", "Automatically check for updates"),
            Current.AutomaticallyCheckForUpdates, value => Current.AutomaticallyCheckForUpdates = value);
        var check = new Button
        {
            Content = Text("立即检查", "Check now"),
            HorizontalAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(12, 4, 12, 4),
            Margin = new Thickness(0, 8, 0, 0)
        };
        check.Click += (_, _) => ((App)Application.Current).CheckForUpdates(this);
        page.Children.Add(check);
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

    private void AddHistoryCheck(Panel page)
    {
        string title = Text("是否记录播放历史", "Record playback history");
        var check = new CheckBox { IsChecked = Current.RememberHistory, VerticalAlignment = VerticalAlignment.Center };
        check.Checked += (_, _) => SetRememberHistory(true);
        check.Unchecked += (_, _) =>
        {
            if (!ConfirmDisableHistory(this))
                check.IsChecked = true;
        };
        AddRow(page, title, check);
    }

    private void AddNumber(Panel page, string title, int value, int min, int max, Action<int> change,
        int[]? presets = null)
    {
        var number = new TextBox { Text = value.ToString(), Width = 54, HorizontalContentAlignment = HorizontalAlignment.Right };
        void Apply(int next)
        {
            next = Math.Clamp(next, min, max);
            number.Text = next.ToString();
            if (updatingPages || next == value)
                return;
            value = next;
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
        var presetLabel = Label(Text("快速设置:", "Quick settings:"));
        presetLabel.Margin = new Thickness(0, 8, 0, 0);
        page.Children.Add(presetLabel);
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
        AddNumber(page, Text("画面双击间隔（毫秒，可输入 100–500）", "Video double-click interval (100–500 ms)"),
            Current.DoubleClickMilliseconds, 100, 500, value => Current.DoubleClickMilliseconds = value);
        AddCheck(page, Text("首次点击仅激活窗口", "First click only activates the window"),
            Current.ActivateOnFirstClick, value => Current.ActivateOnFirstClick = value);
        AddCheck(page, Text("反转滚轮音量方向", "Reverse wheel volume direction"),
            Current.ReverseWheel, value => Current.ReverseWheel = value);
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
