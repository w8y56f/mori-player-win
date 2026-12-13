using System.Runtime.InteropServices;
using System.Windows;
using Forms = System.Windows.Forms;
using static MoriPlayer.PlayerSettings;

namespace MoriPlayer;

public partial class App : Application
{
    private readonly List<MainWindow> players = [];
    private SettingsWindow? settings;
    private Forms.NotifyIcon? tray;
    private System.Drawing.Icon? trayImage;
    private bool shuttingDown;
    private readonly Mutex runningPlayer = new(false, $"{Profile}.Running");
    internal UpdateService Updates { get; private set; } = null!;

    protected override void OnStartup(StartupEventArgs e)
    {
        ApplyTheme();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnSystemPreferenceChanged;
        base.OnStartup(e);
        Changed += UpdateTray;
        UpdateTray();
        OpenPlayer(e.Args.FirstOrDefault());
        Updates = new UpdateService(this);
        Updates.Start();
    }

    private void OnSystemPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs e) =>
        Dispatcher.BeginInvoke(ApplyTheme);

    public void OpenPlayer(string? path = null)
    {
        if (ActivateSettings())
            return;

        var player = new MainWindow(path);
        players.Add(player);
        player.Closed += (_, _) =>
        {
            players.Remove(player);
            if (!shuttingDown && players.Count == 0 && PlayerSettings.Current.ExitWithLastWindow)
                ExitPlayer();
        };
        if (players.Count == 1)
            MainWindow = player;
        player.Show();
    }

    public void OpenSettings(MainWindow? owner = null)
    {
        if (ActivateSettings())
            return;

        owner ??= players.FirstOrDefault(player => player.HasPlayerFocus)
            ?? players.FirstOrDefault(player => player.IsVisible && player.WindowState != WindowState.Minimized);
        settings = new SettingsWindow
        {
            Owner = owner,
            WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner
        };
        // An owned dialog inherits the pinned owner's topmost position in Windows.
        var pinnedPlayers = players.Where(player => player.Topmost).ToArray();
        try
        {
            foreach (var player in pinnedPlayers)
                player.Topmost = false;
            settings.ShowDialog();
        }
        finally
        {
            settings = null;
            foreach (var player in pinnedPlayers.Where(players.Contains))
            {
                player.Topmost = true;
                player.UpdateTopmostButton();
            }
        }
    }

    private bool ActivateSettings()
    {
        if (settings is null)
            return false;

        if (settings.WindowState == WindowState.Minimized)
            settings.WindowState = WindowState.Normal;
        settings.Activate();
        return true;
    }

    public void RefreshShortcuts() => settings?.RefreshShortcuts();

    private void UpdateTray()
    {
        if (PlayerSettings.Current.ExitWithLastWindow)
        {
            ReleaseTray();
            if (players.Count == 0 && settings is not null)
                Dispatcher.InvokeAsync(ExitPlayer);
            return;
        }
        if (tray is null)
        {
            trayImage = LoadTrayImage();
            tray = new Forms.NotifyIcon { Icon = trayImage, Text = "Mori Player" };
            tray.DoubleClick += (_, _) => OpenFromTray();
        }
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(Text("打开播放器", "Open player"), null, (_, _) => OpenFromTray());
        menu.Items.Add(Text("设置", "Settings"), null, (_, _) => OpenSettings());
        menu.Items.Add(Text("检查更新…", "Check for updates…"), null, (_, _) => CheckForUpdates());
        menu.Items.Add(Text("退出", "Exit"), null, (_, _) => ExitPlayer());
        var previous = tray.ContextMenuStrip;
        tray.ContextMenuStrip = menu;
        previous?.Dispose();
        tray.Visible = true;
    }

    private void OpenFromTray()
    {
        if (ActivateSettings())
            return;

        if (players.FirstOrDefault() is not { } player)
        {
            OpenPlayer();
            return;
        }
        if (player.WindowState == WindowState.Minimized)
            player.WindowState = WindowState.Normal;
        player.Activate();
    }

    private static System.Drawing.Icon LoadTrayImage()
    {
        var resource = GetResourceStream(new Uri("pack://application:,,,/Assets/Mori.png"));
        using var stream = resource.Stream;
        using var image = new System.Drawing.Bitmap(stream);
        using var resized = new System.Drawing.Bitmap(image, 32, 32);
        IntPtr handle = resized.GetHicon();
        try
        {
            using var icon = System.Drawing.Icon.FromHandle(handle);
            return (System.Drawing.Icon)icon.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    private void ReleaseTray()
    {
        tray?.ContextMenuStrip?.Dispose();
        tray?.Dispose();
        tray = null;
        trayImage?.Dispose();
        trayImage = null;
    }

    internal void CheckForUpdates(Window? owner = null) =>
        Updates.CheckManually(settings ?? owner ?? players.FirstOrDefault(player => player.IsActive));

    internal void ExitPlayer()
    {
        shuttingDown = true;
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Updates?.Dispose();
        Changed -= UpdateTray;
        ReleaseTray();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnSystemPreferenceChanged;
        Flush();
        base.OnExit(e);
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
