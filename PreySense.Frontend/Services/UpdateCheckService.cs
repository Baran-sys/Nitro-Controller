using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using PreySense.Helpers;

namespace PreySense.Frontend.Services
{
    public static class UpdateCheckService
    {
        public static string CurrentVersion => typeof(UpdateCheckService).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        public static string DisplayVersion => "v" + CurrentVersion;
        private const string LatestReleaseApi = "https://api.github.com/repos/Baran-sys/PreySense-Nitro/releases/latest";
        private const string ReleasesUrl = "https://github.com/Baran-sys/PreySense-Nitro/releases";
        private const long MinPlausibleExeBytes = 1024 * 1024;       // 1 MB
        private const long MaxPlausibleExeBytes = 400L * 1024 * 1024; // 400 MB

        private static readonly HttpClient SharedHttpClient = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("PreySense");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        /// <summary>
        /// Parses a SHA-256 hex digest from either a GitHub asset digest ("sha256:&lt;hex&gt;")
        /// or a SHA256SUMS / .sha256 sidecar text file matching <paramref name="assetFileName"/>.
        /// </summary>
        public static string? ParseExpectedSha256(string? text, string assetFileName = "PreySense.exe")
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string trimmed = text.Trim();
            if (trimmed.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
            {
                string hex = trimmed["sha256:".Length..].Trim();
                return IsValidSha256Hex(hex) ? hex.ToLowerInvariant() : null;
            }

            foreach (string rawLine in trimmed.Split('\n'))
            {
                string line = rawLine.Trim();
                if (string.IsNullOrEmpty(line) || line.StartsWith('#')) continue;
                string[] parts = line.Split(new[] { ' ', '\t', '*' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 1 && IsValidSha256Hex(parts[0]))
                {
                    if (parts.Length == 1 || parts[^1].EndsWith(assetFileName, StringComparison.OrdinalIgnoreCase))
                        return parts[0].ToLowerInvariant();
                }
            }
            return null;
        }

        public static bool IsValidSha256Hex(string? hex)
        {
            if (string.IsNullOrWhiteSpace(hex) || hex.Length != 64) return false;
            foreach (char c in hex)
            {
                bool ok = (c is >= '0' and <= '9') || (c is >= 'a' and <= 'f') || (c is >= 'A' and <= 'F');
                if (!ok) return false;
            }
            return true;
        }

        /// <summary>
        /// Validates that a downloaded update file is a real Windows PE executable of plausible size
        /// and matches the expected SHA-256 checksum.
        /// </summary>
        public static (bool Valid, string Reason) ValidateDownloadedExecutable(string filePath, string expectedSha256Hex, long? minBytesOverride = null)
        {
            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return (false, "Downloaded update file is missing.");
            if (!IsValidSha256Hex(expectedSha256Hex))
                return (false, "Release did not provide a valid SHA-256 checksum; manual download required.");

            var info = new FileInfo(filePath);
            long minBytes = minBytesOverride ?? MinPlausibleExeBytes;
            if (info.Length < minBytes || info.Length > MaxPlausibleExeBytes)
                return (false, $"Unexpected executable size ({info.Length} bytes).");

            // Check DOS "MZ" header + PE signature at e_lfanew.
            using (var fs = File.OpenRead(filePath))
            {
                byte[] header = new byte[64];
                if (fs.Read(header, 0, header.Length) < 64 || header[0] != (byte)'M' || header[1] != (byte)'Z')
                    return (false, "Downloaded file is not a valid Windows PE executable (missing MZ header).");
                int peOffset = BitConverter.ToInt32(header, 60);
                if (peOffset < 64 || peOffset + 4 > info.Length)
                    return (false, "Downloaded file has an invalid PE header offset.");
                fs.Position = peOffset;
                byte[] peSig = new byte[4];
                if (fs.Read(peSig, 0, 4) < 4 || peSig[0] != (byte)'P' || peSig[1] != (byte)'E' || peSig[2] != 0 || peSig[3] != 0)
                    return (false, "Downloaded file is missing the PE\\0\\0 signature.");
            }

            using var hashStream = File.OpenRead(filePath);
            string actualHex = Convert.ToHexString(SHA256.HashData(hashStream)).ToLowerInvariant();
            if (!string.Equals(actualHex, expectedSha256Hex.ToLowerInvariant(), StringComparison.Ordinal))
                return (false, $"SHA-256 mismatch (expected {expectedSha256Hex[..12]}..., got {actualHex[..12]}...).");

            return (true, "Verified PE image and SHA-256 checksum.");
        }

        /// <summary>
        /// Safely replaces <paramref name="currentExePath"/> with <paramref name="verifiedNewExePath"/>
        /// using an atomic rename to `.old` with automatic rollback on failure.
        /// </summary>
        public static bool ApplyVerifiedReplacement(string currentExePath, string verifiedNewExePath, out string error)
        {
            error = string.Empty;
            string backupPath = currentExePath + ".old";
            try
            {
                if (File.Exists(backupPath))
                    File.Delete(backupPath);
                File.Move(currentExePath, backupPath);
                try
                {
                    File.Move(verifiedNewExePath, currentExePath);
                    return true;
                }
                catch (Exception moveEx)
                {
                    // Roll back immediately so the user is never left without PreySense.exe.
                    try
                    {
                        if (!File.Exists(currentExePath) && File.Exists(backupPath))
                            File.Move(backupPath, currentExePath);
                    }
                    catch { }
                    error = $"Update replacement failed (rolled back): {moveEx.Message}";
                    return false;
                }
            }
            catch (Exception ex)
            {
                error = $"Could not stage update backup: {ex.Message}";
                return false;
            }
        }

        public static void CleanupPreviousBackupExecutable()
        {
            try
            {
                string? exe = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exe)) return;
                string backup = exe + ".old";
                if (File.Exists(backup))
                    File.Delete(backup);
            }
            catch { }
        }

        public static async Task CheckForUpdatesAsync(bool isManualCheck = false)
        {
            try
            {
                string json = await SharedHttpClient.GetStringAsync(LatestReleaseApi);
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("tag_name", out var tagProperty))
                {
                    if (isManualCheck) await ShowUpToDateNoticeAsync();
                    return;
                }

                string? latestTag = tagProperty.GetString();
                if (string.IsNullOrWhiteSpace(latestTag))
                {
                    if (isManualCheck) await ShowUpToDateNoticeAsync();
                    return;
                }

                string normalizedTag = latestTag.TrimStart('v', 'V').Split('-', '+')[0];
                if (!Version.TryParse(normalizedTag, out Version? latest) ||
                    !Version.TryParse(CurrentVersion, out Version? current) ||
                    latest <= current)
                {
                    if (isManualCheck) await ShowUpToDateNoticeAsync();
                    return;
                }

                string releaseUrl = ReleasesUrl;
                if (doc.RootElement.TryGetProperty("html_url", out var htmlUrl) &&
                    htmlUrl.GetString() is { Length: > 0 } pageUrl)
                {
                    releaseUrl = pageUrl;
                }

                // Inspect release assets for PreySense.exe + SHA-256 digest / SHA256SUMS.
                string? exeDownloadUrl = null;
                string? expectedSha256 = null;
                string? checksumAssetUrl = null;
                if (doc.RootElement.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    foreach (var asset in assets.EnumerateArray())
                    {
                        string? name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                        string? url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url)) continue;

                        if (name.Equals("PreySense.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            exeDownloadUrl = url;
                            if (asset.TryGetProperty("digest", out var digestProp))
                                expectedSha256 = ParseExpectedSha256(digestProp.GetString(), name);
                        }
                        else if (name.Equals("PreySense.exe.sha256", StringComparison.OrdinalIgnoreCase)
                            || name.Equals("SHA256SUMS", StringComparison.OrdinalIgnoreCase))
                        {
                            checksumAssetUrl ??= url;
                        }
                    }
                }

                if (expectedSha256 is null && checksumAssetUrl is not null)
                {
                    try
                    {
                        string sums = await SharedHttpClient.GetStringAsync(checksumAssetUrl);
                        expectedSha256 = ParseExpectedSha256(sums, "PreySense.exe");
                    }
                    catch { }
                }

                bool canAutoInstall = exeDownloadUrl is not null && expectedSha256 is not null
                    && !string.IsNullOrWhiteSpace(Environment.ProcessPath)
                    && Path.GetFileName(Environment.ProcessPath).Equals("PreySense.exe", StringComparison.OrdinalIgnoreCase);

                bool confirmUpdate = await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    var mw = Application.Current.MainWindow;
                    if (!isManualCheck && (mw == null || !mw.IsVisible))
                        return false;

                    string msg = canAutoInstall
                        ? LocalizationService.Format("Version {0} of PreySense is available (SHA-256 verified update ready).", latestTag)
                        : LocalizationService.Format("Version {0} of PreySense is available. Open GitHub Releases to download manually.", latestTag);

                    var dialog = new Views.CustomModalDialog
                    {
                        Owner = mw,
                        Title = $"PreySense — {LocalizationService.Translate("Update Available")}",
                        HeaderSubtitle = $" — {LocalizationService.Translate("Update Available")}",
                        Message = msg,
                        ConfirmText = LocalizationService.Translate(canAutoInstall ? "Update Now" : "Download"),
                        CancelText = LocalizationService.Translate("Later"),
                        ShowCancelButton = true
                    };

                    return dialog.ShowDialog() == true;
                });

                if (!confirmUpdate)
                    return;

                if (!canAutoInstall)
                {
                    using var _ = Process.Start(new ProcessStartInfo { FileName = releaseUrl, UseShellExecute = true });
                    return;
                }

                string currentExe = Environment.ProcessPath!;
                string stagedExe = Path.Combine(Path.GetDirectoryName(currentExe)!, $"PreySense.{latestTag}.staged.exe");
                try
                {
                    using var resp = await SharedHttpClient.GetAsync(exeDownloadUrl!, HttpCompletionOption.ResponseHeadersRead);
                    resp.EnsureSuccessStatusCode();
                    await using (var fs = File.Create(stagedExe))
                    {
                        await resp.Content.CopyToAsync(fs);
                    }

                    var (valid, reason) = ValidateDownloadedExecutable(stagedExe, expectedSha256!);
                    if (!valid)
                    {
                        try { File.Delete(stagedExe); } catch { }
                        AppLogger.Error($"[Updater] Refused update {latestTag}: {reason}");
                        using var _ = Process.Start(new ProcessStartInfo { FileName = releaseUrl, UseShellExecute = true });
                        return;
                    }

                    if (!ApplyVerifiedReplacement(currentExe, stagedExe, out string replaceError))
                    {
                        try { if (File.Exists(stagedExe)) File.Delete(stagedExe); } catch { }
                        AppLogger.Error($"[Updater] {replaceError}");
                        using var _ = Process.Start(new ProcessStartInfo { FileName = releaseUrl, UseShellExecute = true });
                        return;
                    }

                    AppLogger.Log($"[Updater] SHA-256 verified update {latestTag} installed; restarting PreySense.");
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = currentExe,
                        Arguments = "--updated",
                        UseShellExecute = true
                    });
                    Application.Current.Dispatcher.Invoke(() => Application.Current.Shutdown(0));
                }
                catch (Exception dlEx)
                {
                    try { if (File.Exists(stagedExe)) File.Delete(stagedExe); } catch { }
                    AppLogger.Error($"[Updater] Automatic update failed: {dlEx.Message}");
                    using var _ = Process.Start(new ProcessStartInfo { FileName = releaseUrl, UseShellExecute = true });
                }
            }
            catch (Exception ex)
            {
                string msg = (ex is HttpRequestException || ex is System.Net.Sockets.SocketException || ex is OperationCanceledException)
                    ? $"Update check skipped (network unreachable or timed out: {ex.Message})"
                    : $"Update check failed: {ex.Message}";
                AppLogger.Log(msg);

                if (isManualCheck)
                {
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        var dialog = new Views.CustomModalDialog
                        {
                            Owner = Application.Current.MainWindow,
                            Title = "PreySense",
                            HeaderSubtitle = LocalizationService.Translate(" — Update Check"),
                            Message = LocalizationService.Translate("PreySense could not connect to GitHub. Please check your internet connection."),
                            ConfirmText = LocalizationService.Translate("OK"),
                            ShowCancelButton = false
                        };
                        dialog.ShowDialog();
                    });
                }
            }
        }

        private static async Task ShowUpToDateNoticeAsync()
        {
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var dialog = new Views.CustomModalDialog
                {
                    Owner = Application.Current.MainWindow,
                    Title = "PreySense",
                    HeaderSubtitle = LocalizationService.Translate(" — Update Check"),
                    Message = LocalizationService.Format("PreySense is up to date (v{0}).", CurrentVersion),
                    ConfirmText = LocalizationService.Translate("OK"),
                    ShowCancelButton = false
                };
                dialog.ShowDialog();
            });
        }
    }
}
