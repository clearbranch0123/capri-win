using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;

namespace Capri.Desktop.Core.Updates;

public enum CapriInstallFlavor
{
    DevSource,
    InstallerSelfContained,
    InstallerFrameworkDependent,
    PortableSelfContained,
    PortableFrameworkDependent,
}

public sealed record ReleaseAssetInfo(string Name, string DownloadUrl, long SizeBytes);

public sealed record UpdateCheckResult(
    bool UpdateAvailable,
    string CurrentVersion,
    string LatestVersion,
    string ReleaseUrl,
    string ReleaseNotes,
    CapriInstallFlavor Flavor,
    ReleaseAssetInfo? MatchedAsset,
    ReleaseAssetInfo? ChecksumsAsset);

public static class CapriUpdater
{
    public const string DefaultReleasesApiUrl = "https://api.github.com/repos/clearbranch0123/capri-win/releases/latest";

    private static readonly HttpClient SharedHttp = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Capri-Desktop", "1.0.0"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    public static CapriInstallFlavor DetectInstallFlavor(string appBaseDir)
    {
        if (string.IsNullOrWhiteSpace(appBaseDir))
        {
            return CapriInstallFlavor.DevSource;
        }
        var norm = appBaseDir.Replace('/', '\\');
        if (norm.Contains("\\bin\\Release\\", StringComparison.OrdinalIgnoreCase)
            || norm.Contains("\\bin\\Debug\\", StringComparison.OrdinalIgnoreCase))
        {
            return CapriInstallFlavor.DevSource;
        }

        bool isInstaller = File.Exists(Path.Combine(appBaseDir, "unins000.exe"));
        bool isSelfContained = File.Exists(Path.Combine(appBaseDir, "coreclr.dll"));

        return (isInstaller, isSelfContained) switch
        {
            (true, true) => CapriInstallFlavor.InstallerSelfContained,
            (true, false) => CapriInstallFlavor.InstallerFrameworkDependent,
            (false, true) => CapriInstallFlavor.PortableSelfContained,
            (false, false) => CapriInstallFlavor.PortableFrameworkDependent,
        };
    }

    public static int CompareSemVer(string? leftRaw, string? rightRaw)
    {
        var (lMaj, lMin, lPat, lPre) = ParseSemVer(leftRaw);
        var (rMaj, rMin, rPat, rPre) = ParseSemVer(rightRaw);

        int c = lMaj.CompareTo(rMaj);
        if (c != 0) return c;
        c = lMin.CompareTo(rMin);
        if (c != 0) return c;
        c = lPat.CompareTo(rPat);
        if (c != 0) return c;

        // Stable release > pre-release (e.g. 0.8.0 > 0.8.0-rc1)
        if (string.IsNullOrEmpty(lPre) && !string.IsNullOrEmpty(rPre)) return 1;
        if (!string.IsNullOrEmpty(lPre) && string.IsNullOrEmpty(rPre)) return -1;
        return string.Compare(lPre, rPre, StringComparison.OrdinalIgnoreCase);
    }

    private static (int Major, int Minor, int Patch, string Pre) ParseSemVer(string? raw)
    {
        var s = (raw ?? string.Empty).Trim();
        if (s.StartsWith('v') || s.StartsWith('V'))
        {
            s = s[1..];
        }
        string pre = string.Empty;
        int dash = s.IndexOf('-');
        if (dash >= 0)
        {
            pre = s[(dash + 1)..];
            s = s[..dash];
        }
        var parts = s.Split('.');
        int maj = parts.Length > 0 && int.TryParse(parts[0], out var a) ? a : 0;
        int min = parts.Length > 1 && int.TryParse(parts[1], out var b) ? b : 0;
        int pat = parts.Length > 2 && int.TryParse(parts[2], out var c) ? c : 0;
        return (maj, min, pat, pre);
    }

    public static bool IsTrustedGitHubDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        var host = uri.Host.ToLowerInvariant();
        return host == "github.com"
            || host == "objects.githubusercontent.com"
            || host == "release-assets.githubusercontent.com";
    }

    public static bool IsTrustedGitHubWebUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return false;
        }
        return string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            && string.Equals(uri.Host, "github.com", StringComparison.OrdinalIgnoreCase);
    }

    public static (ReleaseAssetInfo? Asset, ReleaseAssetInfo? Checksums) SelectReleaseAssets(
        IReadOnlyList<ReleaseAssetInfo> assets,
        CapriInstallFlavor flavor)
    {
        ReleaseAssetInfo? checksums = assets.FirstOrDefault(a =>
            a.Name.StartsWith("SHA256SUMS", StringComparison.OrdinalIgnoreCase)
            && a.Name.EndsWith(".txt", StringComparison.OrdinalIgnoreCase));

        static bool MatchesFlavor(string name, CapriInstallFlavor flv) => flv switch
        {
            CapriInstallFlavor.InstallerSelfContained =>
                (name.StartsWith("Capri-Win-", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-sc-Setup.exe", StringComparison.OrdinalIgnoreCase))
                || (name.StartsWith("Capri-Setup-win-x64-sc-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)),
            CapriInstallFlavor.InstallerFrameworkDependent =>
                (name.StartsWith("Capri-Win-", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-fd-Setup.exe", StringComparison.OrdinalIgnoreCase))
                || (name.StartsWith("Capri-Setup-win-x64-fd-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)),
            CapriInstallFlavor.PortableSelfContained =>
                (name.StartsWith("Capri-Win-", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-sc-Portable.zip", StringComparison.OrdinalIgnoreCase))
                || (name.StartsWith("Capri-Portable-win-x64-sc-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)),
            CapriInstallFlavor.PortableFrameworkDependent =>
                (name.StartsWith("Capri-Win-", StringComparison.OrdinalIgnoreCase) && name.EndsWith("-fd-Portable.zip", StringComparison.OrdinalIgnoreCase))
                || (name.StartsWith("Capri-Portable-win-x64-fd-", StringComparison.OrdinalIgnoreCase) && name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)),
            _ => false,
        };

        ReleaseAssetInfo? matched = flavor == CapriInstallFlavor.DevSource
            ? null
            : assets.FirstOrDefault(a => MatchesFlavor(a.Name, flavor));

        return (matched, checksums);
    }

    public static Dictionary<string, string> ParseSha256Sums(string content)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(content))
        {
            return map;
        }
        foreach (var rawLine in content.TrimStart('\uFEFF').Split('\n'))
        {
            var line = rawLine.Trim().TrimStart('\uFEFF');
            if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;
            var parts = line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) continue;
            var hash = parts[0].Trim().ToLowerInvariant();
            var name = parts[1].Trim().TrimStart('*');
            if (hash.Length == 64 && hash.All(Uri.IsHexDigit) && !string.IsNullOrEmpty(name))
            {
                map[name] = hash;
            }
        }
        return map;
    }

    public static async Task<bool> VerifyFileSha256Async(string filePath, string expectedSha256, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256) || !File.Exists(filePath))
        {
            return false;
        }
        await using var fs = File.OpenRead(filePath);
        var digest = await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false);
        var actual = Convert.ToHexString(digest).ToLowerInvariant();
        return string.Equals(actual, expectedSha256.Trim().ToLowerInvariant(), StringComparison.Ordinal);
    }

    public static UpdateCheckResult ParseReleaseJson(
        string json,
        string currentVersion,
        CapriInstallFlavor flavor)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var tag = root.TryGetProperty("tag_name", out var tagP) && tagP.ValueKind == JsonValueKind.String
            ? (tagP.GetString() ?? string.Empty).Trim()
            : string.Empty;
        const string defaultReleasesUrl = "https://github.com/clearbranch0123/capri-win/releases";
        var rawHtmlUrl = root.TryGetProperty("html_url", out var urlP) && urlP.ValueKind == JsonValueKind.String
            ? (urlP.GetString() ?? string.Empty).Trim()
            : defaultReleasesUrl;
        var htmlUrl = IsTrustedGitHubWebUrl(rawHtmlUrl) ? rawHtmlUrl : defaultReleasesUrl;
        var body = root.TryGetProperty("body", out var bodyP) && bodyP.ValueKind == JsonValueKind.String
            ? (bodyP.GetString() ?? string.Empty).Trim()
            : string.Empty;

        var assets = new List<ReleaseAssetInfo>();
        if (root.TryGetProperty("assets", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in arr.EnumerateArray())
            {
                var name = item.TryGetProperty("name", out var np) && np.ValueKind == JsonValueKind.String
                    ? (np.GetString() ?? string.Empty)
                    : string.Empty;
                var dl = item.TryGetProperty("browser_download_url", out var dp) && dp.ValueKind == JsonValueKind.String
                    ? (dp.GetString() ?? string.Empty)
                    : string.Empty;
                long size = item.TryGetProperty("size", out var sp) && sp.ValueKind == JsonValueKind.Number
                    ? sp.GetInt64()
                    : 0;
                if (!string.IsNullOrWhiteSpace(name) && IsTrustedGitHubDownloadUrl(dl))
                {
                    assets.Add(new ReleaseAssetInfo(name, dl, size));
                }
            }
        }

        var (matched, checksums) = SelectReleaseAssets(assets, flavor);
        bool available = !string.IsNullOrEmpty(tag) && CompareSemVer(tag, currentVersion) > 0;
        return new UpdateCheckResult(
            UpdateAvailable: available,
            CurrentVersion: currentVersion,
            LatestVersion: tag,
            ReleaseUrl: htmlUrl,
            ReleaseNotes: body,
            Flavor: flavor,
            MatchedAsset: matched,
            ChecksumsAsset: checksums);
    }

    public static async Task<UpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        string appBaseDir,
        string apiUrl = DefaultReleasesApiUrl,
        CancellationToken ct = default)
    {
        var flavor = DetectInstallFlavor(appBaseDir);
        using var resp = await SharedHttp.GetAsync(apiUrl, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return ParseReleaseJson(json, currentVersion, flavor);
    }

    public static async Task<string> DownloadAndVerifyAssetAsync(
        UpdateCheckResult check,
        string targetDir,
        IProgress<int>? progress = null,
        CancellationToken ct = default)
    {
        if (check.MatchedAsset is null)
        {
            throw new InvalidOperationException("No matching release asset found for this installation type.");
        }
        if (check.ChecksumsAsset is null)
        {
            throw new InvalidOperationException("Release does not include SHA256SUMS manifest; refusing unverified download.");
        }
        if (!IsTrustedGitHubDownloadUrl(check.MatchedAsset.DownloadUrl)
            || !IsTrustedGitHubDownloadUrl(check.ChecksumsAsset.DownloadUrl))
        {
            throw new InvalidOperationException("Untrusted release download URL.");
        }

        // 1. Fetch & parse SHA256SUMS first
        var sumsText = await SharedHttp.GetStringAsync(check.ChecksumsAsset.DownloadUrl, ct).ConfigureAwait(false);
        var sums = ParseSha256Sums(sumsText);
        if (!sums.TryGetValue(check.MatchedAsset.Name, out var expectedHash))
        {
            throw new InvalidOperationException($"Asset '{check.MatchedAsset.Name}' is missing from SHA256SUMS.");
        }

        // 2. Stream download to temp file then verify SHA-256
        Directory.CreateDirectory(targetDir);
        var safeFileName = Path.GetFileName(check.MatchedAsset.Name);
        var finalPath = Path.Combine(targetDir, safeFileName);
        var partPath = finalPath + ".part";

        using (var resp = await SharedHttp.GetAsync(check.MatchedAsset.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? check.MatchedAsset.SizeBytes;
            await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var dst = File.Create(partPath);
            var buf = new byte[65536];
            long readTotal = 0;
            int lastPct = -1;
            while (true)
            {
                int n = await src.ReadAsync(buf, ct).ConfigureAwait(false);
                if (n <= 0) break;
                await dst.WriteAsync(buf.AsMemory(0, n), ct).ConfigureAwait(false);
                readTotal += n;
                if (total > 0 && progress is not null)
                {
                    int pct = (int)Math.Clamp((readTotal * 100L) / total, 0, 100);
                    if (pct != lastPct)
                    {
                        lastPct = pct;
                        progress.Report(pct);
                    }
                }
            }
        }

        bool valid = await VerifyFileSha256Async(partPath, expectedHash, ct).ConfigureAwait(false);
        if (!valid)
        {
            try { File.Delete(partPath); } catch { }
            throw new InvalidOperationException($"SHA-256 verification failed for '{safeFileName}'.");
        }

        File.Move(partPath, finalPath, overwrite: true);
        progress?.Report(100);
        return finalPath;
    }
}
