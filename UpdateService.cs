using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using System.Xml.Linq;
using Microsoft.Win32;
using NetSparkleUpdater.Enums;
using NetSparkleUpdater.SignatureVerifiers;
using static MoriPlayer.PlayerSettings;

namespace MoriPlayer;

internal sealed record PlayerUpdate(Version Version, string Notes, Uri Download, long Size, string Signature);

internal sealed class UpdateService : IDisposable
{
    private static readonly XNamespace Sparkle = "http://www.andymatuschak.org/xml-namespaces/sparkle";
    internal const string Releases = "https://github.com/w8y56f/mori-player-win/releases";
    internal static Version InstalledVersion { get; } = typeof(UpdateService).Assembly.GetName().Version!;
    internal static string WindowTitle => Text("软件更新", "Software update");
    private static readonly string ProfileDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Profile);
    private readonly App app;
    private readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly Uri? feed = ReadUri(Metadata("MoriUpdateFeed"));
    private readonly string? publicKey = Metadata("MoriUpdatePublicKey");
    private UpdateWindow? window;
    private bool checking;
    private bool manualCheckRequested;
    private bool disposed;

    public UpdateService(App app)
    {
        this.app = app;
        timer.Tick += (_, _) => CheckAutomatically();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("MoriPlayer/" + InstalledVersion.ToString(3));
    }

    private bool Configured => feed is not null && !string.IsNullOrWhiteSpace(publicKey);

    public void Start()
    {
        if (!Configured)
            return;
        timer.Start();
        app.Dispatcher.BeginInvoke(CheckAutomatically, DispatcherPriority.ApplicationIdle);
    }

    private void CheckAutomatically()
    {
        if (disposed || checking || window is not null || !Current.AutomaticallyCheckForUpdates || !ReserveAutomaticCheck())
            return;
        _ = CheckAsync(manual: false);
    }

    private static bool ReserveAutomaticCheck()
    {
        try
        {
            Directory.CreateDirectory(ProfileDirectory);
            using var stamp = new FileStream(Path.Combine(ProfileDirectory, "update-check.txt"),
                FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            using var reader = new StreamReader(stamp, leaveOpen: true);
            DateTimeOffset now = DateTimeOffset.UtcNow;
            if (DateTimeOffset.TryParseExact(reader.ReadToEnd(), "O", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var previous) && now >= previous && now - previous < TimeSpan.FromHours(24))
                return false;

            stamp.SetLength(0);
            using var writer = new StreamWriter(stamp, leaveOpen: true);
            writer.Write(now.ToString("O", CultureInfo.InvariantCulture));
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning(error.ToString());
            return false;
        }
    }

    public void CheckManually(Window? owner)
    {
        if (window is not null)
        {
            window.Activate();
            return;
        }
        var dialog = OpenWindow(owner);
        if (!Configured)
        {
            dialog.ShowStatus(Text("此版本尚未配置更新源。", "This build has no update feed configured."));
            return;
        }
        dialog.ShowStatus(Text("正在检查更新…", "Checking for updates…"));
        if (checking)
            manualCheckRequested = true;
        else
            _ = CheckAsync(manual: true);
    }

    private UpdateWindow OpenWindow(Window? owner)
    {
        var dialog = new UpdateWindow(this, owner is { IsVisible: true } ? owner : null);
        window = dialog;
        dialog.Closed += (_, _) => window = null;
        dialog.Show();
        return dialog;
    }

    private async Task CheckAsync(bool manual)
    {
        checking = true;
        manualCheckRequested = manual;
        try
        {
            // A quiet check that gains a window while awaiting the network becomes a manual check.
            bool chinese = Chinese;
            var (update, incompatible) = await ReadFeedAsync(chinese, lifetime.Token);
            if (disposed)
                return;
            if (update is not null)
            {
                if (window is null &&
                    (manualCheckRequested || !Current.AutomaticallyCheckForUpdates ||
                        Current.SkippedUpdateVersion == update.Version.ToString(3)))
                    return;
                var dialog = window ?? OpenWindow(app.Windows.OfType<Window>().FirstOrDefault(candidate => candidate.IsActive));
                dialog.ShowUpdate(update, IsInstalled());
            }
            else
            {
                window?.ShowStatus(incompatible
                    ? Text("新版不支持此 Windows 版本。", "The update requires a newer version of Windows.")
                    : Text("已是最新版。", "You’re up to date."));
            }
        }
        catch (Exception error)
        {
            if (!disposed)
            {
                Trace.TraceWarning(error.ToString());
                window?.ShowStatus(Text("检查更新失败。请稍后重试。", "Couldn’t check for updates. Try again later."));
            }
        }
        finally
        {
            checking = false;
        }
    }

    private async Task<(PlayerUpdate? Update, bool Incompatible)> ReadFeedAsync(bool chinese, CancellationToken token)
    {
        byte[] xml = await ReadAssetAsync(feed!, 1024 * 1024, token);
        var signatureUri = new UriBuilder(feed!) { Path = feed!.AbsolutePath + ".signature" }.Uri;
        byte[] signature = await ReadAssetAsync(signatureUri, 1024, token);
        return await Task.Run(() =>
        {
            if (Verifier().VerifySignature(System.Text.Encoding.ASCII.GetString(signature).Trim(), xml) != ValidationResult.Valid)
                throw new InvalidDataException("Invalid appcast signature.");
            using var stream = new MemoryStream(xml);
            var channel = XDocument.Load(stream).Root?.Element("channel")
                ?? throw new InvalidDataException("Missing appcast channel.");
            bool incompatible = false;
            PlayerUpdate? best = null;
            foreach (var item in channel.Elements("item"))
            {
                var enclosure = item.Element("enclosure");
                if ((string?)enclosure?.Attribute(Sparkle + "os") != "windows-x64")
                    continue;
                if (!Version.TryParse((string?)enclosure.Attribute(Sparkle + "version"), out var version)
                    || version.Build < 0 || version.Revision != -1
                    || !Version.TryParse((string?)item.Element(Sparkle + "minimumSystemVersion"), out var minimum)
                    || !long.TryParse((string?)enclosure.Attribute("length"), NumberStyles.None, CultureInfo.InvariantCulture, out long size)
                    || size is <= 0 or > 1024L * 1024 * 1024
                    || ReadUri((string?)enclosure.Attribute("url")) is not { } download
                    || string.IsNullOrWhiteSpace((string?)enclosure.Attribute(Sparkle + "edSignature")))
                    throw new InvalidDataException("Invalid Windows update entry.");
                if (new Version(version.Major, version.Minor, version.Build, 0) <= InstalledVersion)
                    continue;
                if (Environment.OSVersion.Version < minimum)
                {
                    incompatible = true;
                    continue;
                }
                string notes = (string?)item.Elements("description").FirstOrDefault(description =>
                    (string?)description.Attribute(XNamespace.Xml + "lang") == (chinese ? "zh-CN" : "en"))
                    ?? (string?)item.Element("description") ?? "";
                if (best is null || version > best.Version)
                    best = new PlayerUpdate(version, notes, download, size, enclosure.Attribute(Sparkle + "edSignature")!.Value);
            }
            return (best, incompatible);
        }, token);
    }

    private async Task<byte[]> ReadAssetAsync(Uri uri, int limit, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
        response.EnsureSuccessStatusCode();
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
        using var output = new MemoryStream();
        await CopyAsync(input, output, limit, null, timeout.Token);
        return output.ToArray();
    }

    public async Task<string> DownloadAsync(PlayerUpdate update, IProgress<int> progress, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromMinutes(20));
        string folder = Directory.CreateTempSubdirectory("MoriPlayerUpdate-").FullName;
        string path = Path.Combine(folder, "MoriPlayer-Setup.exe");
        try
        {
            using var response = await http.GetAsync(update.Download, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            response.EnsureSuccessStatusCode();
            await using (var input = await response.Content.ReadAsStreamAsync(timeout.Token))
            await using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true))
            {
                if (await CopyAsync(input, output, update.Size, progress, timeout.Token) != update.Size)
                    throw new InvalidDataException("Incomplete installer.");
            }
            await Task.Run(() => VerifyInstaller(update, path), timeout.Token);
            timeout.Token.ThrowIfCancellationRequested();
            return path;
        }
        catch
        {
            DeleteDownload(path);
            throw;
        }
    }

    private static async Task<long> CopyAsync(Stream input, Stream output, long limit, IProgress<int>? progress,
        CancellationToken token)
    {
        var buffer = new byte[81920];
        long total = 0;
        int lastPercent = -1;
        int length;
        while ((length = await input.ReadAsync(buffer, token)) > 0)
        {
            total += length;
            if (total > limit)
                throw new InvalidDataException("Update response exceeds its size limit.");
            await output.WriteAsync(buffer.AsMemory(0, length), token);
            int percent = (int)(total * 100 / limit);
            if (percent != lastPercent)
                progress?.Report(percent);
            lastPercent = percent;
        }
        return total;
    }

    private Ed25519Checker Verifier() => new(SecurityMode.Strict, publicKey, publicKeyFile: null,
        readFileBeingVerifiedInChunks: true);

    private void VerifyInstaller(PlayerUpdate update, string path)
    {
        if (Verifier().VerifySignatureOfFile(update.Signature, path) != ValidationResult.Valid)
            throw new InvalidDataException("Invalid installer signature.");
    }

    public async Task InstallAsync(PlayerUpdate update, string path)
    {
        using var guard = File.OpenRead(path);
        await Task.Run(() => VerifyInstaller(update, path));
        if (disposed || !IsInstalled())
            throw new InvalidOperationException("Installed app path could not be verified.");
        using var process = Process.Start(new ProcessStartInfo(path)
        {
            UseShellExecute = false,
            Arguments = "/MORIUPDATE /SILENT /NORESTART /LOG"
        }) ?? throw new InvalidOperationException("Installer did not start.");
        window?.KeepInstallerForSetup();
        app.ExitPlayer();
    }

    internal static void DeleteDownload(string path)
    {
        try { Directory.Delete(Path.GetDirectoryName(path)!, recursive: true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning(error.ToString());
        }
    }

    private static bool IsInstalled()
    {
        string? directory = Registry.CurrentUser.OpenSubKey($@"Software\{Profile}\Installer") is { } key
            ? ReadInstallPath(key) : null;
        return directory is not null && string.Equals(Path.Combine(directory, "MoriPlayer.exe"),
            Environment.ProcessPath, StringComparison.OrdinalIgnoreCase);
    }

    private static string? ReadInstallPath(RegistryKey key)
    {
        using (key)
            return key.GetValue("InstallPath") as string;
    }

    private static string? Metadata(string name) => typeof(UpdateService).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(item => item.Key == name)?.Value;

    private static Uri? ReadUri(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps
#if MORI_UPDATE_TEST
            || uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback
#endif
        ) ? uri : null;

    public void Dispose()
    {
        disposed = true;
        timer.Stop();
        lifetime.Cancel();
        lifetime.Dispose();
        http.Dispose();
    }
}
