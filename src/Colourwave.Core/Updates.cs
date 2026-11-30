using System.Security.Cryptography;
using System.Text.Json;

namespace Colourwave.Core;

public sealed record ReleaseInfo(Version Version, string Tag, string InstallerName, string InstallerUrl, string ChecksumsUrl, string Notes);

/// <summary>
/// Pure, testable rules for the auto-updater. An update is only accepted when it comes over HTTPS from GitHub,
/// ships a SHA256SUMS.txt next to the installer, and the downloaded installer matches that hash.
/// </summary>
public static class Updates
{
    public const string LatestReleaseApi = "https://api.github.com/repos/mxyyxml/colourwave/releases/latest";
    public const string ChecksumsAsset = "SHA256SUMS.txt";
    public const long MaxInstallerBytes = 400L * 1024 * 1024;

    static readonly string[] TrustedHosts = { "github.com", "api.github.com", "objects.githubusercontent.com", "release-assets.githubusercontent.com" };

    public static bool IsTrustedUrl(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && TrustedHosts.Contains(u.Host, StringComparer.OrdinalIgnoreCase);

    /// <summary>Parses a GitHub "latest release" response. Returns null unless it is newer than <paramref name="current"/> and complete.</summary>
    public static ReleaseInfo? Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("draft", out var d) && d.GetBoolean()) return null;
        if (root.TryGetProperty("prerelease", out var p) && p.GetBoolean()) return null;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version) || version <= Normalize(current)) return null;

        string? installer = null, installerUrl = null, sumsUrl = null;
        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            var url = a.GetProperty("browser_download_url").GetString();
            if (!IsTrustedUrl(url)) continue;
            if (name.Equals(ChecksumsAsset, StringComparison.OrdinalIgnoreCase)) sumsUrl = url;
            else if (name.StartsWith("Colourwave-Setup", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                     && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0) { installer = name; installerUrl = url; }
        }
        if (installer == null || sumsUrl == null) return null; // no checksum, no update
        var notes = root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "";
        return new ReleaseInfo(version, tag, installer, installerUrl!, sumsUrl, notes.Length > 2000 ? notes[..2000] : notes);
    }

    /// <summary>Reads a `sha256sum`-style file ("hash  filename" or "hash *filename").</summary>
    public static string? ExpectedHash(string sums, string fileName)
    {
        foreach (var line in sums.Split('\n'))
        {
            var parts = line.Trim().Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && parts[0].Length == 64 && parts[0].All(Uri.IsHexDigit)
                && parts[1].Trim().TrimStart('*').Equals(fileName, StringComparison.OrdinalIgnoreCase))
                return parts[0].ToLowerInvariant();
        }
        return null;
    }

    public static string Sha256(Stream s) => Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();

    // Assembly versions are 4-part (1.0.0.0); tags are usually 3-part.
    static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0));
}
