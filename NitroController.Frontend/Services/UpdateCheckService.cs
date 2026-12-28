using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using NitroController.Helpers;

namespace NitroController.Frontend.Services
{
    public static class UpdateCheckService
    {
        public static string CurrentVersion => typeof(UpdateCheckService).Assembly.GetName().Version?.ToString(3) ?? "0.0.0";
        public static string DisplayVersion => "v" + CurrentVersion;
        private const string LatestReleaseApi = "https://api.github.com/repos/Baran-sys/Nitro-Controller/releases/latest";
        private const string ReleasesUrl = "https://github.com/Baran-sys/Nitro-Controller/releases";
        private const string AllowedRepoPrefix = "https://github.com/Baran-sys/Nitro-Controller/";
        private const long MinPlausibleExeBytes = 1024 * 1024;        // 1 MB
        private const long MaxPlausibleExeBytes = 400L * 1024 * 1024; // 400 MB
        private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);

        private static readonly HttpClient MetadataHttpClient = CreateHttpClient(TimeSpan.FromSeconds(15));
        private static readonly HttpClient DownloadHttpClient = CreateHttpClient(Timeout.InfiniteTimeSpan);
        private static int _checkInFlight;
        private static readonly object _pendingLock = new();
        private static PendingUpdateInfo? _pendingUpdate;
        private static bool _pendingPromptShown;

        private sealed record PendingUpdateInfo(
            string LatestTag,
            string ReleaseUrl,
            string? ExeDownloadUrl,
            string? ExpectedSha256,
            bool CanAutoInstall);

        internal const string ExeAssetName = "NitroController.exe";
        internal const string LegacyExeAssetName = "PreySense.exe";

        /// <summary>An exe installed under the old name keeps that name and still updates itself.</summary>
        internal static bool IsUpdatableExeName(string? fileName) =>
            string.Equals(fileName, ExeAssetName, StringComparison.OrdinalIgnoreCase)
            || string.Equals(fileName, LegacyExeAssetName, StringComparison.OrdinalIgnoreCase);

        private static HttpClient CreateHttpClient(TimeSpan timeout)
        {
            var client = new HttpClient { Timeout = timeout };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Nitro-Controller");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return client;
        }

        /// <summary>
        /// Sanitizes a release tag for safe inclusion in a local file name (no path traversal or invalid chars).
        /// </summary>
        public static string SanitizeFileToken(string? tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
                return "update";

            var sb = new StringBuilder(Math.Min(tag.Length, 32));
            foreach (char c in tag)
            {
                bool safe = (c is >= '0' and <= '9')
                         || (c is >= 'a' and <= 'z')
                         || (c is >= 'A' and <= 'Z')
                         || c == '.' || c == '-' || c == '_';
                sb.Append(safe ? c : '_');
                if (sb.Length >= 32) break;
            }

            string result = sb.ToString().Trim('.', '_', '-');
            return string.IsNullOrWhiteSpace(result) ? "update" : result;
        }

        /// <summary>
        /// Validates that a GitHub release page URL points strictly to the official Nitro-Controller repository over HTTPS.
        /// </summary>
        public static bool IsAllowedReleasePageUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            return uri.AbsoluteUri.StartsWith(AllowedRepoPrefix, StringComparison.OrdinalIgnoreCase)
                || uri.AbsoluteUri.StartsWith("https://github.com/Baran-sys/PreySense-Nitro/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Validates that an asset download URL comes from official GitHub release hosts over HTTPS.
        /// </summary>
        public static bool IsAllowedDownloadUrl(string? url)
        {
            if (string.IsNullOrWhiteSpace(url)) return false;
            if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return false;
            if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
            if (uri.AbsoluteUri.StartsWith("https://github.com/Baran-sys/Nitro-Controller/releases/download/", StringComparison.OrdinalIgnoreCase)
                || uri.AbsoluteUri.StartsWith("https://github.com/Baran-sys/PreySense-Nitro/releases/download/", StringComparison.OrdinalIgnoreCase))
                return true;
            return string.Equals(uri.Host, "objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
                || string.Equals(uri.Host, "release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Parses a SHA-256 hex digest from either a GitHub asset digest ("sha256:&lt;hex&gt;")
        /// or a SHA256SUMS / .sha256 sidecar text file matching <paramref name="assetFileName"/>.
        /// </summary>
        public static string? ParseExpectedSha256(string? text, string assetFileName = ExeAssetName)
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
                    // Roll back immediately so the user is never left without NitroController.exe.
                    error = UpdateInstaller.RestoreBackup(currentExePath, out string restoreError)
                        ? $"Update replacement failed (rolled back): {moveEx.Message}"
                        : $"Update replacement failed: {moveEx.Message} {restoreError}";
                    return false;
                }
            }
            catch (Exception ex)
            {
                error = $"Could not stage update backup: {ex.Message}";
                return false;
            }
        }

        /// <summary>
        /// Starts the exe that was just put in place. If Windows refuses it, the previous version comes back:
        /// this instance has already released the hardware and is about to exit either way.
        /// </summary>
        private static void StartInstalledVersion(string exe, FileStream verified)
        {
            var start = new ProcessStartInfo { FileName = exe, Arguments = "--updated", UseShellExecute = true };
            try
            {
                using var started = Process.Start(start);
                return;
            }
            catch (Exception ex) { AppLogger.Error($"[Updater] The new version failed to start: {ex.Message}"); }

            verified.Dispose();
            if (!UpdateInstaller.RestoreBackup(exe, out string error))
            {
                AppLogger.Error($"[Updater] {error}");
                return;
            }
            try { using var previous = Process.Start(start); }
            catch (Exception ex) { AppLogger.Error($"[Updater] The previous version failed to start: {ex.Message}"); }
        }

        /// <summary>
        /// If a background startup check discovered an update while the app was hidden (--minimized),
        /// presents the prompt once the user opens the main window.
        /// </summary>
        public static async Task TryPromptPendingUpdateAsync()
        {
            // Before the queued update is taken: a check that is still running must not make it disappear.
            if (Interlocked.CompareExchange(ref _checkInFlight, 1, 0) != 0)
                return;

            try
            {
                PendingUpdateInfo? pending;
                lock (_pendingLock)
                {
                    if (_pendingUpdate is null || _pendingPromptShown)
                        return;
                    _pendingPromptShown = true;
                    pending = _pendingUpdate;
                    _pendingUpdate = null;
                }

                await PromptAndInstallUpdateAsync(pending, isManualCheck: false);
            }
            catch (Exception ex)
            {
                AppLogger.Error($"[Updater] Pending update prompt failed: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _checkInFlight, 0);
            }
        }

        public static async Task CheckForUpdatesAsync(bool isManualCheck = false)
        {
            if (Interlocked.CompareExchange(ref _checkInFlight, 1, 0) != 0)
            {
                AppLogger.Log("[Updater] Update check already in progress; skipping duplicate request.");
                return;
            }

            try
            {
                string json = await MetadataHttpClient.GetStringAsync(LatestReleaseApi);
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
                    htmlUrl.GetString() is { Length: > 0 } pageUrl &&
                    IsAllowedReleasePageUrl(pageUrl))
                {
                    releaseUrl = pageUrl;
                }

                // Inspect release assets for NitroController.exe + SHA-256 digest / SHA256SUMS.
                string? exeDownloadUrl = null;
                string? expectedSha256 = null;
                string? checksumAssetUrl = null;
                string? exeAssetName = null;
                if (doc.RootElement.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
                {
                    foreach (var asset in assets.EnumerateArray())
                    {
                        string? name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                        string? url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(url)) continue;

                        // Prefer the current name; releases also carry the old one for versions called PreySense.
                        if ((name.Equals(ExeAssetName, StringComparison.OrdinalIgnoreCase)
                            || (exeAssetName is null && name.Equals(LegacyExeAssetName, StringComparison.OrdinalIgnoreCase)))
                            && IsAllowedDownloadUrl(url))
                        {
                            exeAssetName = name;
                            expectedSha256 = null;
                            exeDownloadUrl = url;
                            if (asset.TryGetProperty("digest", out var digestProp))
                                expectedSha256 = ParseExpectedSha256(digestProp.GetString(), name);
                        }
                        else if ((name.Equals(ExeAssetName + ".sha256", StringComparison.OrdinalIgnoreCase)
                            || name.Equals("SHA256SUMS", StringComparison.OrdinalIgnoreCase))
                            && IsAllowedDownloadUrl(url))
                        {
                            checksumAssetUrl ??= url;
                        }
                    }
                }

                if (expectedSha256 is null && checksumAssetUrl is not null)
                {
                    try
                    {
                        string sums = await MetadataHttpClient.GetStringAsync(checksumAssetUrl);
                        expectedSha256 = ParseExpectedSha256(sums, exeAssetName ?? ExeAssetName);
                    }
                    catch (Exception ignored) { AppLogger.Ignored(ignored); }
                }

                bool canAutoInstall = exeDownloadUrl is not null && expectedSha256 is not null
                    && !string.IsNullOrWhiteSpace(Environment.ProcessPath)
                    && IsUpdatableExeName(Path.GetFileName(Environment.ProcessPath))
                    && !UpdateInstaller.IsLink(Environment.ProcessPath);

                var info = new PendingUpdateInfo(latestTag, releaseUrl, exeDownloadUrl, expectedSha256, canAutoInstall);

                bool isWindowVisible = await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    var mw = Application.Current?.MainWindow;
                    return mw is not null && mw.IsVisible;
                });

                if (!isManualCheck && !isWindowVisible)
                {
                    lock (_pendingLock)
                    {
                        _pendingUpdate = info;
                        _pendingPromptShown = false;
                    }
                    AppLogger.Log($"[Updater] Update {latestTag} queued until main window is opened.");
                    return;
                }

                await PromptAndInstallUpdateAsync(info, isManualCheck);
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
                            Title = "Nitro-Controller",
                            HeaderSubtitle = LocalizationService.Translate(" — Update Check"),
                            Message = LocalizationService.Translate("Nitro-Controller could not connect to GitHub. Please check your internet connection."),
                            ConfirmText = LocalizationService.Translate("OK"),
                            ShowCancelButton = false
                        };
                        dialog.ShowDialog();
                    });
                }
            }
            finally
            {
                Interlocked.Exchange(ref _checkInFlight, 0);
            }
        }

        private static async Task PromptAndInstallUpdateAsync(PendingUpdateInfo info, bool isManualCheck)
        {
            bool confirmUpdate = await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var mw = Application.Current?.MainWindow;
                if (!isManualCheck && (mw == null || !mw.IsVisible))
                    return false;

                string msg = info.CanAutoInstall
                    ? LocalizationService.Format("Version {0} of Nitro-Controller is available (SHA-256 verified update ready).", info.LatestTag)
                    : LocalizationService.Format("Version {0} of Nitro-Controller is available. Open GitHub Releases to download manually.", info.LatestTag);

                var dialog = new Views.CustomModalDialog
                {
                    Owner = mw,
                    Title = $"Nitro-Controller — {LocalizationService.Translate("Update Available")}",
                    HeaderSubtitle = $" — {LocalizationService.Translate("Update Available")}",
                    Message = msg,
                    ConfirmText = LocalizationService.Translate(info.CanAutoInstall ? "Update Now" : "Download"),
                    CancelText = LocalizationService.Translate("Later"),
                    ShowCancelButton = true
                };

                return dialog.ShowDialog() == true;
            });

            if (!confirmUpdate)
                return;

            if (!info.CanAutoInstall)
            {
                OpenSafeReleaseUrl(info.ReleaseUrl);
                return;
            }

            string currentExe = Environment.ProcessPath!;
            string safeTag = SanitizeFileToken(info.LatestTag);
            string stagedExe = UpdateInstaller.StagedPathFor(currentExe, safeTag);

            using var cts = new CancellationTokenSource(DownloadTimeout);
            Views.CustomModalDialog? progressDialog = null;
            try
            {
                progressDialog = await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    var dlg = new Views.CustomModalDialog
                    {
                        Owner = Application.Current?.MainWindow,
                        Title = $"Nitro-Controller — {LocalizationService.Translate("Downloading Update")}",
                        HeaderSubtitle = $" — {LocalizationService.Translate("Downloading Update")}",
                        Message = LocalizationService.Format("Downloading Nitro-Controller {0}...", info.LatestTag),
                        CancelText = LocalizationService.Translate("Cancel"),
                        ShowConfirmButton = false,
                        ShowCancelButton = true,
                        AllowClose = false,
                        ShowProgress = true,
                        OnCancelRequested = () =>
                        {
                            try { cts.Cancel(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                        }
                    };
                    dlg.UpdateProgress(0, "0%", indeterminate: true);
                    dlg.Show();
                    return dlg;
                });

                using var resp = await DownloadHttpClient.GetAsync(info.ExeDownloadUrl!, HttpCompletionOption.ResponseHeadersRead, cts.Token);
                resp.EnsureSuccessStatusCode();
                long? totalBytes = resp.Content.Headers.ContentLength;

                await using (var source = await resp.Content.ReadAsStreamAsync(cts.Token))
                await using (var fs = new FileStream(stagedExe, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    byte[] buffer = new byte[81920];
                    long downloaded = 0;
                    long lastUiTicks = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer, cts.Token)) > 0)
                    {
                        await fs.WriteAsync(buffer.AsMemory(0, read), cts.Token);
                        downloaded += read;
                        if (downloaded > MaxPlausibleExeBytes)
                            throw new InvalidDataException("The download is larger than any real release.");

                        long now = Environment.TickCount64;
                        if (now - lastUiTicks >= 100 || (totalBytes.HasValue && downloaded >= totalBytes.Value))
                        {
                            lastUiTicks = now;
                            if (totalBytes.HasValue && totalBytes.Value > 0)
                            {
                                double pct = Math.Clamp(downloaded * 100.0 / totalBytes.Value, 0, 100);
                                string detail = $"{pct:0}% ({downloaded / (1024.0 * 1024.0):0.0} / {totalBytes.Value / (1024.0 * 1024.0):0.0} MB)";
                                progressDialog?.UpdateProgress(pct, detail, indeterminate: false);
                            }
                            else
                            {
                                string detail = $"{downloaded / (1024.0 * 1024.0):0.0} MB";
                                progressDialog?.UpdateProgress(0, detail, indeterminate: true);
                            }
                        }
                    }
                }

                progressDialog?.UpdateProgress(100, LocalizationService.Translate("Verifying SHA-256..."), indeterminate: true);

                var (valid, reason) = ValidateDownloadedExecutable(stagedExe, info.ExpectedSha256!);
                if (!valid)
                {
                    try { File.Delete(stagedExe); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    AppLogger.Error($"[Updater] Refused update {info.LatestTag}: {reason}");
                    await CloseDialogAsync(progressDialog);
                    progressDialog = null;
                    OpenSafeReleaseUrl(info.ReleaseUrl);
                    return;
                }

                if (!ApplyVerifiedReplacement(currentExe, stagedExe, out string replaceError))
                {
                    try { if (File.Exists(stagedExe)) File.Delete(stagedExe); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                    AppLogger.Error($"[Updater] {replaceError}");
                    await CloseDialogAsync(progressDialog);
                    progressDialog = null;
                    OpenSafeReleaseUrl(info.ReleaseUrl);
                    return;
                }

                // Checked again in its final place and kept locked until it runs: between the first check and
                // the move, another program could have swapped the file.
                using FileStream? installed = UpdateInstaller.OpenVerified(currentExe, info.ExpectedSha256!);
                if (installed is null)
                {
                    bool restored = UpdateInstaller.RestoreBackup(currentExe, out string restoreError);
                    AppLogger.Error($"[Updater] Refused update {info.LatestTag}: the file changed after it was checked. {(restored ? "Rolled back." : restoreError)}");
                    await CloseDialogAsync(progressDialog);
                    progressDialog = null;
                    OpenSafeReleaseUrl(info.ReleaseUrl);
                    return;
                }

                await CloseDialogAsync(progressDialog);
                progressDialog = null;

                AppLogger.Log($"[Updater] SHA-256 verified update {info.LatestTag} installed; restarting Nitro-Controller.");
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    if (Application.Current is App app)
                        app.PrepareForUpdateRestart();
                });

                // The hardware is already shut down here, so this process must end even if the new one cannot start.
                StartInstalledVersion(currentExe, installed);
                Application.Current.Dispatcher.Invoke(() => Application.Current.Shutdown(0));
            }
            catch (OperationCanceledException)
            {
                try { if (File.Exists(stagedExe)) File.Delete(stagedExe); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                AppLogger.Log($"[Updater] Update download for {info.LatestTag} was cancelled or timed out.");
            }
            catch (Exception dlEx)
            {
                try { if (File.Exists(stagedExe)) File.Delete(stagedExe); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                AppLogger.Error($"[Updater] Automatic update failed: {dlEx.Message}");
                OpenSafeReleaseUrl(info.ReleaseUrl);
            }
            finally
            {
                await CloseDialogAsync(progressDialog);
            }
        }

        private static async Task CloseDialogAsync(Views.CustomModalDialog? dialog)
        {
            if (dialog is null) return;
            try
            {
                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    dialog.AllowClose = true;
                    if (dialog.IsLoaded)
                        dialog.Close();
                });
            }
            catch (Exception ignored) { AppLogger.Ignored(ignored); }
        }

        private static void OpenSafeReleaseUrl(string url)
        {
            _ = UnelevatedLauncher.OpenWebPageAsync(IsAllowedReleasePageUrl(url) ? url : ReleasesUrl);
        }

        private static async Task ShowUpToDateNoticeAsync()
        {
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var dialog = new Views.CustomModalDialog
                {
                    Owner = Application.Current.MainWindow,
                    Title = "Nitro-Controller",
                    HeaderSubtitle = LocalizationService.Translate(" — Update Check"),
                    Message = LocalizationService.Format("Nitro-Controller is up to date (v{0}).", CurrentVersion),
                    ConfirmText = LocalizationService.Translate("OK"),
                    ShowCancelButton = false
                };
                dialog.ShowDialog();
            });
        }
    }
}
