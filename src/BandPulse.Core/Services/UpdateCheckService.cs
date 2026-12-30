using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace BandPulse.Services;

public sealed record ReleaseUpdateInfo(
    Version Version,
    string TagName,
    string Name,
    string ReleaseNotes,
    string HtmlUrl,
    string? InstallerUrl,
    string? InstallerFileName,
    long InstallerSizeBytes,
    string? InstallerSha256,
    string? ChecksumsUrl);

public sealed record UpdateCheckResult(
    bool Ok,
    bool UpdateAvailable,
    ReleaseUpdateInfo? Release,
    string Message);

/// <summary>
/// Checks public GitHub Releases for a newer BandPulse version and downloads + verifies
/// the Windows Setup installer. Asset selection and SHA-256 digest parsing match
/// Signal DX Digi Decoder: prefer an .exe whose name contains "Setup", and read the
/// GitHub asset digest field "sha256:" plus 64 hex characters.
/// </summary>
public sealed class UpdateCheckService
{
    public const string GitHubOwner = "cjk9cjs-cyber";
    public const string GitHubRepo = "signal-dx-bandpulse";
    public const string DefaultLatestReleaseApiUrl =
        "https://api.github.com/repos/cjk9cjs-cyber/signal-dx-bandpulse/releases/latest";
    public const string ReleasesUrl =
        "https://github.com/cjk9cjs-cyber/signal-dx-bandpulse/releases";
    public const string SetupAssetSuffix = "-Setup.exe";
    public const string ChecksumsAssetName = "SHA256SUMS.txt";

    static readonly HttpClient ApiHttp = CreateClient(TimeSpan.FromSeconds(12));
    static readonly HttpClient DownloadHttp = CreateClient(TimeSpan.FromMinutes(10));

    static HttpClient CreateClient(TimeSpan timeout)
    {
        var client = new HttpClient { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("SignalDxBandPulse", "1.0.1"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public async Task<UpdateCheckResult> CheckLatestAsync(
        string currentVersionText,
        CancellationToken ct = default,
        string? apiUrl = null)
    {
        if (!TryParseVersion(currentVersionText, out var current))
            current = new Version(0, 0, 0);

        try
        {
            using var resp = await ApiHttp.GetAsync(apiUrl ?? DefaultLatestReleaseApiUrl, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new UpdateCheckResult(
                    false, false, null,
                    $"Update check failed (HTTP {(int)resp.StatusCode}).");
            }

            string json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            var parsed = ParseReleaseJson(json, current);
            if (parsed.Release is { InstallerSha256: null, ChecksumsUrl: not null } release)
            {
                string? hash = await TryReadChecksumsAsync(release.ChecksumsUrl, release.InstallerFileName, ct)
                    .ConfigureAwait(false);
                if (!string.IsNullOrWhiteSpace(hash))
                {
                    parsed = parsed with
                    {
                        Release = release with { InstallerSha256 = hash }
                    };
                }
            }

            return parsed;
        }
        catch (OperationCanceledException)
        {
            return new UpdateCheckResult(false, false, null, "Update check canceled.");
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, null, $"Update check failed: {ex.Message}");
        }
    }

    public static UpdateCheckResult ParseReleaseJson(string json, Version currentVersion)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("draft", out var draftProp) && draftProp.ValueKind == JsonValueKind.True)
                return new UpdateCheckResult(true, false, null, $"Up to date ({FormatVersion(currentVersion)}).");

            string tag = GetString(root, "tag_name");
            if (!TryParseVersion(tag, out var latest))
            {
                return new UpdateCheckResult(
                    false, false, null,
                    $"Could not read version from latest release tag '{tag}'.");
            }

            string name = GetString(root, "name");
            if (string.IsNullOrWhiteSpace(name))
                name = $"Signal DX BandPulse {FormatVersion(latest)}";

            string body = GetString(root, "body");
            string htmlUrl = GetString(root, "html_url");

            string? installerUrl = null;
            string? installerName = null;
            long installerSize = 0;
            string? installerSha256 = null;
            string? checksumsUrl = null;

            if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    string assetName = GetString(asset, "name");
                    if (assetName.Equals(ChecksumsAssetName, StringComparison.OrdinalIgnoreCase))
                    {
                        string sumsUrl = GetString(asset, "browser_download_url");
                        if (!string.IsNullOrWhiteSpace(sumsUrl))
                            checksumsUrl = sumsUrl;
                        continue;
                    }

                    if (!assetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        continue;

                    bool isPreferred = IsPreferredInstaller(assetName);
                    if (installerUrl is not null && !isPreferred)
                        continue;

                    string dlUrl = GetString(asset, "browser_download_url");
                    if (string.IsNullOrWhiteSpace(dlUrl))
                        continue;

                    installerUrl = dlUrl;
                    installerName = assetName;
                    installerSize = asset.TryGetProperty("size", out var sz) && sz.TryGetInt64(out long bytes)
                        ? bytes
                        : 0;
                    installerSha256 = ParseSha256Digest(GetString(asset, "digest"));
                }
            }

            var info = new ReleaseUpdateInfo(
                latest,
                tag,
                name,
                body,
                htmlUrl,
                installerUrl,
                installerName,
                installerSize,
                installerSha256,
                checksumsUrl);

            bool newer = Normalize3(latest) > Normalize3(currentVersion);
            string msg = newer
                ? $"Update {FormatVersion(latest)} available (current {FormatVersion(currentVersion)})."
                : $"You are up to date ({FormatVersion(currentVersion)}).";

            return new UpdateCheckResult(true, newer, info, msg);
        }
        catch (Exception ex)
        {
            return new UpdateCheckResult(false, false, null, $"Invalid release metadata: {ex.Message}");
        }
    }

    public static bool IsPreferredInstaller(string? assetName) =>
        !string.IsNullOrWhiteSpace(assetName) &&
        assetName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
        assetName.Contains("Setup", StringComparison.OrdinalIgnoreCase);

    public static string ExpectedSetupFileName(Version version) =>
        $"BandPulse-{FormatVersion(version)}{SetupAssetSuffix}";

    public async Task<string> DownloadInstallerAsync(
        ReleaseUpdateInfo release,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(release.InstallerUrl))
            throw new InvalidOperationException("No Windows installer (.exe) is attached to this release.");

        string? expected = release.InstallerSha256;
        if (string.IsNullOrWhiteSpace(expected) && !string.IsNullOrWhiteSpace(release.ChecksumsUrl))
            expected = await TryReadChecksumsAsync(release.ChecksumsUrl, release.InstallerFileName, ct).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(expected))
            throw new InvalidOperationException(
                "This release has no SHA-256 digest, so the installer was not downloaded.");

        string safeName = SanitizeFileName(
            release.InstallerFileName ?? ExpectedSetupFileName(release.Version));
        string dir = Path.Combine(Path.GetTempPath(), "SignalDxBandPulse", "Updates");
        Directory.CreateDirectory(dir);

        string finalPath = Path.Combine(dir, safeName);
        string partPath = finalPath + ".part";

        if (File.Exists(finalPath) && VerifySha256(finalPath, expected))
        {
            progress?.Report(1.0);
            return finalPath;
        }

        try
        {
            using var resp = await DownloadHttp.GetAsync(
                release.InstallerUrl,
                HttpCompletionOption.ResponseHeadersRead,
                ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            long total = resp.Content.Headers.ContentLength ?? release.InstallerSizeBytes;
            await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using (var dst = new FileStream(partPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                var buffer = new byte[81920];
                long downloaded = 0;
                int read;
                while ((read = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    downloaded += read;
                    if (total > 0)
                        progress?.Report(Math.Clamp((double)downloaded / total, 0.0, 1.0));
                }
            }

            if (!VerifySha256(partPath, expected))
            {
                TryDelete(partPath);
                throw new InvalidOperationException(
                    "Downloaded installer failed SHA-256 verification and was deleted.");
            }

            File.Move(partPath, finalPath, overwrite: true);
            progress?.Report(1.0);
            return finalPath;
        }
        catch
        {
            TryDelete(partPath);
            throw;
        }
    }

    public static bool VerifySha256(string filePath, string expectedHex)
    {
        if (string.IsNullOrWhiteSpace(expectedHex) || !File.Exists(filePath))
            return false;

        string expected = expectedHex.Trim();
        if (expected.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            expected = expected["sha256:".Length..].Trim();

        using var fs = File.OpenRead(filePath);
        byte[] hash = SHA256.HashData(fs);
        string actual = Convert.ToHexString(hash);
        return actual.Equals(expected, StringComparison.OrdinalIgnoreCase);
    }

    public static bool TryParseVersion(string? raw, out Version version)
    {
        version = new Version(0, 0, 0);
        if (string.IsNullOrWhiteSpace(raw)) return false;

        string s = raw.Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
            s = s[1..];

        int cut = s.IndexOfAny(['-', '+']);
        if (cut >= 0)
            s = s[..cut];

        if (!Version.TryParse(s, out var parsed))
            return false;

        version = Normalize3(parsed);
        return true;
    }

    public static string FormatVersion(Version v)
    {
        var n = Normalize3(v);
        return $"{n.Major}.{n.Minor}.{n.Build}";
    }

    public static string? ParseSha256Digest(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        string s = digest.Trim();
        if (s.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            s = s["sha256:".Length..].Trim();
        return s.Length == 64 && s.All(Uri.IsHexDigit) ? s : null;
    }

    public static string? ParseSha256Sums(string text, string? fileName)
    {
        if (string.IsNullOrWhiteSpace(text) || string.IsNullOrWhiteSpace(fileName))
            return null;

        foreach (string raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            string line = raw.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;

            string? hash = null;
            string? name = null;

            if (line.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                string rest = line["sha256:".Length..].Trim();
                int split = rest.IndexOfAny([' ', '\t']);
                if (split < 0) continue;
                hash = rest[..split].Trim();
                name = rest[(split + 1)..].Trim().TrimStart('*');
            }
            else
            {
                int split = line.IndexOfAny([' ', '\t']);
                if (split < 0) continue;
                hash = line[..split].Trim();
                name = line[(split + 1)..].Trim().TrimStart('*');
            }

            if (name.Equals(fileName, StringComparison.OrdinalIgnoreCase))
                return ParseSha256Digest(hash);
        }

        return null;
    }

    async Task<string?> TryReadChecksumsAsync(string url, string? fileName, CancellationToken ct)
    {
        try
        {
            using var resp = await ApiHttp.GetAsync(url, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) return null;
            string text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            return ParseSha256Sums(text, fileName);
        }
        catch
        {
            return null;
        }
    }

    static Version Normalize3(Version v) =>
        new(Math.Max(0, v.Major), Math.Max(0, v.Minor), Math.Max(0, v.Build));

    static string GetString(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? ""
            : "";

    static string SanitizeFileName(string name)
    {
        string clean = Path.GetFileName(name);
        foreach (char c in Path.GetInvalidFileNameChars())
            clean = clean.Replace(c, '_');
        return string.IsNullOrWhiteSpace(clean) ? "BandPulse-Setup.exe" : clean;
    }

    static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { /* ignore */ }
    }
}
