using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;

namespace EQTray;

internal sealed record ReleaseInfo(Version Version, string VersionText, string Tag, string InstallerUrl);

/// <summary>
/// Checks the GitHub releases page for a newer EQ Tray and installs the setup
/// program from there. The check and the download go directly to github.com.
/// </summary>
internal static class UpdateService
{
    private const string RepoPath = "Javi8px/eq-tray";
    private const string LatestReleaseUrl = "https://api.github.com/repos/" + RepoPath + "/releases/latest";
    private const string Tag = "v";

    public static Version CurrentVersion { get; } = ReadCurrentVersion();

    public static string CurrentVersionText { get; } =
        CurrentVersion.Build > 0 ? CurrentVersion.ToString(3) : CurrentVersion.ToString(2);

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("EQTray/" + CurrentVersionText);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    private static Version ReadCurrentVersion()
    {
        var version = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0, 0);
        return Normalize(version);
    }

    private static Version Normalize(Version version)
    {
        return new Version(
            version.Major,
            version.Minor,
            Math.Max(version.Build, 0),
            Math.Max(version.Revision, 0));
    }

    /// <summary>
    /// Reads the latest published release from GitHub. Returns null when the
    /// release is missing or is a draft or pre-release.
    /// </summary>
    public static async Task<ReleaseInfo?> GetLatestReleaseAsync()
    {
        using var response = await Http.GetAsync(LatestReleaseUrl).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (root.TryGetProperty("draft", out var draft) && draft.GetBoolean())
        {
            return null;
        }

        if (root.TryGetProperty("prerelease", out var prerelease) && prerelease.GetBoolean())
        {
            return null;
        }

        var tag = root.TryGetProperty("tag_name", out var tagElement) ? tagElement.GetString() ?? "" : "";
        var versionText = tag.TrimStart('v', 'V');
        if (!Version.TryParse(versionText, out var version))
        {
            return null;
        }

        string? url = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.TryGetProperty("name", out var nameElement)
                    ? nameElement.GetString() ?? ""
                    : "";
                if (!name.StartsWith("EQTray-Setup-", StringComparison.OrdinalIgnoreCase)
                    || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                url = asset.TryGetProperty("browser_download_url", out var urlElement)
                    ? urlElement.GetString()
                    : null;
                if (!string.IsNullOrWhiteSpace(url))
                {
                    break;
                }
            }
        }

        url ??= $"https://github.com/{RepoPath}/releases/download/{tag}/EQTray-Setup-{versionText}.exe";
        return new ReleaseInfo(Normalize(version), version.ToString(3), tag, url);
    }

    /// <summary>Downloads the setup program to the temp folder and returns its path.</summary>
    public static async Task<string> DownloadInstallerAsync(ReleaseInfo release)
    {
        var path = Path.Combine(Path.GetTempPath(), $"EQTray-Setup-{release.VersionText}.exe");
        using var response = await Http.GetAsync(release.InstallerUrl, HttpCompletionOption.ResponseHeadersRead)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
        await input.CopyToAsync(output).ConfigureAwait(false);
        return path;
    }

    /// <summary>
    /// Starts a short script as administrator. The script waits for EQ Tray to close,
    /// runs the setup program silently, then starts EQ Tray again. Windows shows the
    /// usual permission prompt. Throws Win32Exception 1223 when the user cancels it.
    /// </summary>
    public static void StartInstallerAndRestart(string installerPath, string appPath)
    {
        var scriptPath = Path.Combine(Path.GetTempPath(), "EQTray-update.cmd");
        var script = new StringBuilder()
            .AppendLine("@echo off")
            .AppendLine("ping -n 3 127.0.0.1 >nul")
            .AppendLine($"\"{installerPath}\" /VERYSILENT /SUPPRESSMSGBOXES /NORESTART")
            .AppendLine($"start \"\" \"{appPath}\"")
            .AppendLine("del \"%~f0\" >nul 2>&1")
            .ToString();
        File.WriteAllText(scriptPath, script, Encoding.Default);

        var info = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = $"/d /c \"\"{scriptPath}\"\"",
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
            WorkingDirectory = Path.GetTempPath()
        };
        Process.Start(info);
    }
}
