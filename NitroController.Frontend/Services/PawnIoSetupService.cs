using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using NitroController.Core.Hardware;

namespace NitroController.Frontend.Services;

/// <summary>
/// Checks whether the official signed PawnIO driver is installed and guides the user
/// through one-click download, Authenticode verification, and installation if missing.
/// </summary>
public static class PawnIoSetupService
{
    private const string PawnIoReleasesApi = "https://api.github.com/repos/namazso/PawnIO.Setup/releases/latest";
    private const string PawnIoWebsiteUrl = "https://pawnio.eu/";
    private static readonly TimeSpan DownloadTimeout = TimeSpan.FromMinutes(5);
    private static readonly HttpClient MetadataHttpClient = CreateHttpClient(TimeSpan.FromSeconds(20));
    private static readonly HttpClient DownloadHttpClient = CreateHttpClient(Timeout.InfiniteTimeSpan);
    private static int _promptShownThisSession;
    private static int _installInFlight;

    private static HttpClient CreateHttpClient(TimeSpan timeout)
    {
        var client = new HttpClient { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Nitro-Controller");
        return client;
    }

    public static bool IsInstalled => PawnIoModule.IsLibraryAvailable;

    public static bool IsAllowedPawnIoDownloadUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        if (uri.AbsoluteUri.StartsWith("https://github.com/namazso/PawnIO.Setup/releases/download/", StringComparison.OrdinalIgnoreCase))
            return true;
        return string.Equals(uri.Host, "objects.githubusercontent.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Host, "release-assets.githubusercontent.com", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Verifies that a downloaded installer carries a valid OS-trusted Authenticode signature via WinVerifyTrust.
    /// </summary>
    public static bool VerifyAuthenticodeSignature(string filePath, out string signerSubject, out string error)
    {
        signerSubject = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            error = "Installer file is missing.";
            return false;
        }

        IntPtr filePathPtr = Marshal.StringToCoTaskMemUni(filePath);
        IntPtr fileInfoPtr = IntPtr.Zero;
        try
        {
            var fileInfo = new WINTRUST_FILE_INFO
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_FILE_INFO>(),
                pcwszFilePath = filePathPtr,
                hFile = IntPtr.Zero,
                pgKnownSubject = IntPtr.Zero
            };
            fileInfoPtr = Marshal.AllocCoTaskMem(Marshal.SizeOf<WINTRUST_FILE_INFO>());
            Marshal.StructureToPtr(fileInfo, fileInfoPtr, false);

            var data = new WINTRUST_DATA
            {
                cbStruct = (uint)Marshal.SizeOf<WINTRUST_DATA>(),
                dwUIChoice = WTD_UI_NONE,
                fdwRevocationChecks = WTD_REVOKE_NONE,
                dwUnionChoice = WTD_CHOICE_FILE,
                pFile = fileInfoPtr,
                dwStateAction = WTD_STATEACTION_VERIFY,
                dwProvFlags = WTD_SAFER_FLAG
            };

            Guid action = WINTRUST_ACTION_GENERIC_VERIFY_V2;
            uint result = WinVerifyTrust(IntPtr.Zero, ref action, ref data);

            // Release state data allocated by WinVerifyTrust.
            data.dwStateAction = WTD_STATEACTION_CLOSE;
            _ = WinVerifyTrust(IntPtr.Zero, ref action, ref data);

            if (result != 0)
            {
                error = $"Authenticode verification failed (WinVerifyTrust=0x{result:X8}).";
                return false;
            }

            try
            {
#pragma warning disable SYSLIB0057
                using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(filePath));
#pragma warning restore SYSLIB0057
                signerSubject = cert.Subject ?? string.Empty;
                if (string.IsNullOrWhiteSpace(signerSubject))
                {
                    error = "Signed file has an empty certificate subject.";
                    return false;
                }
            }
            catch (Exception certEx)
            {
                error = $"Failed to inspect signer certificate: {certEx.Message}";
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            error = $"Authenticode verification error: {ex.Message}";
            return false;
        }
        finally
        {
            if (fileInfoPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(fileInfoPtr);
            if (filePathPtr != IntPtr.Zero) Marshal.FreeCoTaskMem(filePathPtr);
        }
    }

    /// <summary>
    /// Prompts the user to install PawnIO if it is not detected on the system.
    /// Safe to call after startup; runs at most once per session unless forced.
    /// </summary>
    public static async Task<bool> CheckAndPromptAsync(Window? ownerWindow = null, bool forcePrompt = false)
    {
        if (PawnIoModule.RefreshAvailability())
            return true;

        if (!forcePrompt && Interlocked.Exchange(ref _promptShownThisSession, 1) != 0)
            return false;

        bool userWantsInstall = await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            Window? owner = ownerWindow ?? Application.Current.MainWindow;
            if (!forcePrompt && (owner == null || !owner.IsVisible))
                return false;

            var dialog = new Views.CustomModalDialog
            {
                Owner = owner,
                Title = $"Nitro-Controller — {LocalizationService.Translate("PawnIO Driver Required")}",
                HeaderSubtitle = $" — {LocalizationService.Translate("PawnIO Driver Required")}",
                Message = LocalizationService.Translate(
                    "PawnIO is not installed on this PC. Nitro-Controller uses the official Microsoft-signed, anti-cheat-safe PawnIO driver for CPU telemetry, power limits (PL1/PL2), and PROCHOT control.\n\nWould you like to download and install PawnIO now?"),
                ConfirmText = LocalizationService.Translate("Install PawnIO"),
                CancelText = LocalizationService.Translate("Continue Without"),
                ShowCancelButton = true
            };

            return dialog.ShowDialog() == true;
        });

        if (!userWantsInstall)
            return false;

        bool installed = await DownloadAndRunInstallerAsync();
        if (installed)
        {
            CpuDriverRuntime.ResetForReinitialization();
            await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                if (Application.Current?.MainWindow?.DataContext is ViewModels.MainViewModel vm)
                {
                    vm.DiagnosticMessage = LocalizationService.Translate("PawnIO installed and activated successfully.");
                    _ = vm.RefreshProchotLockStateAsync();
                }
            });
            return true;
        }

        return false;
    }

    private static async Task<bool> DownloadAndRunInstallerAsync()
    {
        if (Interlocked.CompareExchange(ref _installInFlight, 1, 0) != 0)
            return false;

        string? installerPath = null;
        Views.CustomModalDialog? progressDialog = null;
        using var cts = new CancellationTokenSource(DownloadTimeout);

        try
        {
            string? downloadUrl = await ResolveLatestSetupUrlAsync(cts.Token);
            if (string.IsNullOrWhiteSpace(downloadUrl) || !IsAllowedPawnIoDownloadUrl(downloadUrl))
            {
                OpenManualDownloadPage();
                return false;
            }

            string tempDir = Path.Combine(Path.GetTempPath(), "Nitro-Controller");
            Directory.CreateDirectory(tempDir);
            installerPath = Path.Combine(tempDir, $"PawnIO_setup_{Environment.ProcessId}.exe");

            progressDialog = await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var dlg = new Views.CustomModalDialog
                {
                    Owner = Application.Current?.MainWindow,
                    Title = $"Nitro-Controller — {LocalizationService.Translate("Installing PawnIO")}",
                    HeaderSubtitle = $" — {LocalizationService.Translate("Installing PawnIO")}",
                    Message = LocalizationService.Translate("Downloading official PawnIO installer..."),
                    CancelText = LocalizationService.Translate("Cancel"),
                    ShowConfirmButton = false,
                    ShowCancelButton = true,
                    AllowClose = false,
                    ShowProgress = true,
                    OnCancelRequested = () => { try { cts.Cancel(); } catch (Exception ignored) { AppLogger.Ignored(ignored); } }
                };
                dlg.UpdateProgress(0, "0%", indeterminate: true);
                dlg.Show();
                return dlg;
            });

            using (var response = await DownloadHttpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead, cts.Token))
            {
                response.EnsureSuccessStatusCode();
                long? totalBytes = response.Content.Headers.ContentLength;
                await using var source = await response.Content.ReadAsStreamAsync(cts.Token);
                await using var dest = new FileStream(installerPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);

                byte[] buffer = new byte[81920];
                long downloaded = 0;
                long lastUiTicks = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cts.Token)) > 0)
                {
                    await dest.WriteAsync(buffer.AsMemory(0, read), cts.Token);
                    downloaded += read;
                    long now = Environment.TickCount64;
                    if (now - lastUiTicks >= 100 || (totalBytes.HasValue && downloaded >= totalBytes.Value))
                    {
                        lastUiTicks = now;
                        if (totalBytes.HasValue && totalBytes.Value > 0)
                        {
                            double pct = Math.Clamp(downloaded * 100.0 / totalBytes.Value, 0, 100);
                            progressDialog?.UpdateProgress(pct, $"{pct:0}%", indeterminate: false);
                        }
                        else
                        {
                            progressDialog?.UpdateProgress(0, $"{downloaded / 1024.0:0} KB", indeterminate: true);
                        }
                    }
                }
            }

            progressDialog?.UpdateProgress(100, LocalizationService.Translate("Verifying digital signature..."), indeterminate: true);

            if (!VerifyAuthenticodeSignature(installerPath, out string signer, out string verifyError))
            {
                AppLogger.Error($"PawnIoSetupService: Refused to launch unverified PawnIO installer: {verifyError}");
                try { File.Delete(installerPath); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                await CloseDialogAsync(progressDialog);
                progressDialog = null;
                OpenManualDownloadPage();
                return false;
            }

            AppLogger.Log($"PawnIoSetupService: Authenticode signature verified ({signer}).");
            await CloseDialogAsync(progressDialog);
            progressDialog = null;

            using var process = Process.Start(new ProcessStartInfo
            {
                FileName = installerPath,
                UseShellExecute = true,
                Verb = "runas"
            });

            if (process is not null)
                await process.WaitForExitAsync();

            try { File.Delete(installerPath); } catch (Exception ignored) { AppLogger.Ignored(ignored); }

            if (PawnIoModule.RefreshAvailability())
            {
                AppLogger.Log("PawnIoSetupService: PawnIO installation verified live.");
                return true;
            }

            AppLogger.Log("PawnIoSetupService: Installer exited but PawnIOLib.dll was not detected yet.");
            return false;
        }
        catch (OperationCanceledException)
        {
            AppLogger.Log("PawnIoSetupService: PawnIO download cancelled or timed out.");
            if (installerPath is not null) try { File.Delete(installerPath); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            return false;
        }
        catch (Exception ex)
        {
            AppLogger.Error($"PawnIoSetupService: Automatic PawnIO setup failed ({ex.Message}); opening official page.");
            if (installerPath is not null) try { File.Delete(installerPath); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
            OpenManualDownloadPage();
            return false;
        }
        finally
        {
            await CloseDialogAsync(progressDialog);
            Interlocked.Exchange(ref _installInFlight, 0);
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

    private static async Task<string?> ResolveLatestSetupUrlAsync(CancellationToken ct)
    {
        try
        {
            string json = await MetadataHttpClient.GetStringAsync(PawnIoReleasesApi, ct);
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                return null;

            foreach (var asset in assets.EnumerateArray())
            {
                string? name = asset.TryGetProperty("name", out var n) ? n.GetString() : null;
                string? url = asset.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
                if (!string.IsNullOrWhiteSpace(name) &&
                    !string.IsNullOrWhiteSpace(url) &&
                    name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                    IsAllowedPawnIoDownloadUrl(url))
                {
                    return url;
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Log($"PawnIoSetupService: Failed to query latest PawnIO release: {ex.Message}");
        }

        return null;
    }

    private static void OpenManualDownloadPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo { FileName = PawnIoWebsiteUrl, UseShellExecute = true });
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }

    // WinTrust P/Invoke for Authenticode verification of downloaded PawnIO installer.
    private const uint WTD_UI_NONE = 2;
    private const uint WTD_REVOKE_NONE = 0;
    private const uint WTD_CHOICE_FILE = 1;
    private const uint WTD_STATEACTION_VERIFY = 1;
    private const uint WTD_STATEACTION_CLOSE = 2;
    private const uint WTD_SAFER_FLAG = 0x00000100;
    private static readonly Guid WINTRUST_ACTION_GENERIC_VERIFY_V2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_FILE_INFO
    {
        public uint cbStruct;
        public IntPtr pcwszFilePath;
        public IntPtr hFile;
        public IntPtr pgKnownSubject;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WINTRUST_DATA
    {
        public uint cbStruct;
        public IntPtr pPolicyCallbackData;
        public IntPtr pSIPClientData;
        public uint dwUIChoice;
        public uint fdwRevocationChecks;
        public uint dwUnionChoice;
        public IntPtr pFile;
        public uint dwStateAction;
        public IntPtr hWVTStateData;
        public IntPtr pwszURLReference;
        public uint dwProvFlags;
        public uint dwUIContext;
        public IntPtr pSignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = false, CharSet = CharSet.Unicode)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, [In] ref Guid pgActionID, [In] ref WINTRUST_DATA pWVTData);
}
