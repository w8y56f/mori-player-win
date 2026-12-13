using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace MoriPlayer;

internal static class FileAssociations
{
    public static readonly IReadOnlyList<string> VideoExtensions =
        Array.AsReadOnly(new[] { ".mp4", ".mkv", ".mov", ".avi", ".wmv", ".mpg", ".mpeg", ".flv", ".rm", ".rmvb", ".webm" });
#if MORI_UPDATE_TEST
    private const string AppName = "Mori Player Update Test";
    private const string ProgId = "MoriPlayerUpdateTest.Video";
#elif DEBUG
    private const string AppName = "Mori Player Dev";
    private const string ProgId = "MoriPlayerDev.Video";
#else
    private const string AppName = "Mori Player";
    private const string ProgId = "MoriPlayer.Video";
#endif
    private const string Capabilities = @"Software\" + ProgId + @"\Capabilities";

    public static string DefaultPlayer(string extension)
    {
        const uint ignoreUnknown = 0x400; // ASSOCF_INIT_IGNOREUNKNOWN
        const uint friendlyAppName = 4;
        const uint progId = 20;
        string? id = Query(progId);
        if (StringComparer.OrdinalIgnoreCase.Equals(id, ProgId))
            return AppName;
        return Query(friendlyAppName) ?? (id is null
            ? PlayerSettings.Text("未设置", "Not set")
            : PlayerSettings.Text("无法读取名称", "Name unavailable"));

        string? Query(uint kind)
        {
            uint size = 0;
            AssocQueryString(ignoreUnknown, kind, extension, null, null, ref size);
            if (size == 0)
                return null;
            var result = new StringBuilder((int)size);
            return AssocQueryString(ignoreUnknown, kind, extension, null, result, ref size) == 0
                && result.Length > 0 ? result.ToString() : null;
        }
    }

    public static bool RegisterAndOpenSettings(IEnumerable<string> selected)
    {
        string[] extensions = VideoExtensions.Intersect(selected, StringComparer.OrdinalIgnoreCase).ToArray();
        if (extensions.Length == 0)
            throw new ArgumentException("No supported extensions selected.", nameof(selected));
        string exe = Environment.ProcessPath ?? throw new InvalidOperationException("Application path unavailable.");

        using var type = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + ProgId);
        type.SetValue("", AppName + " Video");
        using (var command = type.CreateSubKey(@"shell\open\command"))
            command.SetValue("", $"\"{exe}\" \"%1\"");
        using (var icon = type.CreateSubKey("DefaultIcon"))
            icon.SetValue("", $"\"{exe}\",0");
        using var capabilities = Registry.CurrentUser.CreateSubKey(Capabilities);
        capabilities.SetValue("ApplicationName", AppName);
        capabilities.SetValue("ApplicationDescription", "Mori Player — local video player");
        using var associations = capabilities.CreateSubKey("FileAssociations");
        foreach (string extension in extensions)
        {
            associations.SetValue(extension, ProgId);
            using var openWith = Registry.CurrentUser.CreateSubKey(@"Software\Classes\" + extension + @"\OpenWithProgids");
            openWith.SetValue(ProgId, Array.Empty<byte>(), RegistryValueKind.None);
        }
        using (var apps = Registry.CurrentUser.CreateSubKey(@"Software\RegisteredApplications"))
            apps.SetValue(AppName, Capabilities);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);

        const string url = "ms-settings:defaultapps";
        if (Open(url + "?registeredAppUser=" + Uri.EscapeDataString(AppName)))
            return true;
        if (Open(url))
            return false;
        throw new InvalidOperationException("Windows Default apps could not be opened.");
    }

    private static bool Open(string url)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            return true;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(uint flags, uint kind, string association, string? extra,
        StringBuilder? output, ref uint size);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr first, IntPtr second);
}
