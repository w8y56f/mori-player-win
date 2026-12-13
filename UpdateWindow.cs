using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using static MoriPlayer.PlayerSettings;

namespace MoriPlayer;

internal sealed class UpdateWindow : Window
{
    private readonly UpdateService service;
    private readonly StackPanel panel = new() { Margin = new Thickness(22) };
    private readonly TextBlock status = new() { TextWrapping = TextWrapping.Wrap, FontSize = 16 };
    private readonly CheckBox disableAutomatic = new()
    {
        Content = Text("不再自动检查更新", "Stop checking for updates automatically"),
        Margin = new Thickness(0, 12, 0, 4)
    };
    private readonly StackPanel buttons = new()
    {
        Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right
    };
    private CancellationTokenSource? download;
    private string? installer;
    private bool installing;
    private bool closed;

    public UpdateWindow(UpdateService service, Window? owner)
    {
        this.service = service;
        Owner = owner;
        Title = UpdateService.WindowTitle;
        Width = 560;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = owner is null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Panel");
        SetResourceReference(ForegroundProperty, "Ink");
        SourceInitialized += (_, _) => ApplyTitleBar(this);
        status.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        Content = panel;
        Closing += (_, args) => args.Cancel = installing;
        Closed += (_, _) =>
        {
            closed = true;
            download?.Cancel();
            SaveAutomaticPreference();
            if (installer is not null)
                UpdateService.DeleteDownload(installer);
        };
    }

    public void ShowStatus(string message)
    {
        Reset(message);
        AddButton(Text("关闭", "Close"), Close);
    }

    public void ShowUpdate(PlayerUpdate update, bool installed)
    {
        Reset(Text($"发现新版 {update.Version}", $"Version {update.Version} is available"));
        var notes = new TextBlock
        {
            Text = update.Notes, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0)
        };
        notes.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        panel.Children.Insert(1, new ScrollViewer { Content = notes, MaxHeight = 210 });
        panel.Children.Insert(2, disableAutomatic);
        var hint = new TextBlock
        {
            Text = Text("你可以在「关于」中重新开启自动检查更新。",
                "You can turn automatic checks back on in About."),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6)
        };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        panel.Children.Insert(3, hint);
        if (!installed)
        {
            var migration = new TextBlock
            {
                Text = Text("当前运行的是解压版。请从发布页下载并运行安装程序。",
                    "You’re running the ZIP edition. Download and run Setup from the releases page."),
                TextWrapping = TextWrapping.Wrap
            };
            migration.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
            panel.Children.Insert(4, migration);
        }
        AddButton(Text("发布页", "Releases"), OpenReleases);
        AddButton(Text("跳过此版本", "Skip this version"), () =>
        {
            Current.SkippedUpdateVersion = update.Version.ToString(3);
            SaveLater();
            Flush();
            Close();
        });
        AddButton(Text("稍后", "Later"), Close);
        if (installed)
            AddButton(Text("安装更新", "Install update"), () => _ = DownloadAsync(update));
    }

    private async Task DownloadAsync(PlayerUpdate update)
    {
        SaveAutomaticPreference();
        Reset(Text("正在下载安装包…", "Downloading the installer…"));
        var bar = new ProgressBar { Height = 8, Minimum = 0, Maximum = 100, Margin = new Thickness(0, 12, 0, 0) };
        panel.Children.Insert(1, bar);
        using var operation = new CancellationTokenSource();
        download = operation;
        AddButton(Text("取消", "Cancel"), operation.Cancel);
        try
        {
            string path = await service.DownloadAsync(update, new Progress<int>(percent =>
            {
                bar.Value = percent;
                if (percent == 100)
                    status.Text = Text("正在验证安装包…", "Verifying the installer…");
            }), operation.Token);
            if (closed)
            {
                UpdateService.DeleteDownload(path);
                return;
            }
            installer = path;
            Reset(Text("更新已准备就绪。", "The update is ready."));
            AddButton(Text("稍后", "Later"), Close);
            AddButton(Text("安装并重启", "Install and restart"), () => _ = InstallAsync(update, path));
        }
        catch (OperationCanceledException) when (operation.IsCancellationRequested)
        {
            if (!closed)
                ShowUpdate(update, true);
        }
        catch (Exception error)
        {
            Trace.TraceWarning(error.ToString());
            if (!closed)
            {
                ShowUpdate(update, true);
                status.Text = Text("下载或验证安装包失败。请重试。",
                    "Couldn’t download or verify the installer. Try again.");
            }
        }
        finally
        {
            download = null;
        }
    }

    private async Task InstallAsync(PlayerUpdate update, string path)
    {
        installing = true;
        Reset(Text("正在启动安装程序…", "Starting setup…"));
        try
        {
            await service.InstallAsync(update, path);
        }
        catch (Exception error)
        {
            Trace.TraceWarning(error.ToString());
            UpdateService.DeleteDownload(path);
            installer = null;
            ShowUpdate(update, true);
            status.Text = Text("无法启动更新安装。请重新下载或从发布页安装。",
                "Couldn’t start setup. Download again or install from the releases page.");
        }
        finally
        {
            installing = false;
        }
    }

    internal void KeepInstallerForSetup()
    {
        installer = null;
        installing = false;
    }

    private void SaveAutomaticPreference()
    {
        if (disableAutomatic.IsChecked != true)
            return;
        disableAutomatic.IsChecked = false;
        Current.AutomaticallyCheckForUpdates = false;
        NotifyChanged();
        Flush();
    }

    private void Reset(string message)
    {
        panel.Children.Clear();
        buttons.Children.Clear();
        status.Text = message;
        panel.Children.Add(status);
        panel.Children.Add(buttons);
    }

    private void AddButton(string label, Action action)
    {
        var button = new Button
        {
            Content = label, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(6, 12, 0, 0)
        };
        button.Click += (_, _) => action();
        buttons.Children.Add(button);
    }

    private void OpenReleases()
    {
        try { Process.Start(new ProcessStartInfo(UpdateService.Releases) { UseShellExecute = true }); }
        catch (Exception error)
        {
            Trace.TraceWarning(error.ToString());
            status.Text = UpdateService.Releases;
        }
    }
}
