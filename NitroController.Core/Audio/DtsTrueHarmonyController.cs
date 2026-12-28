using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;
using NitroController.Helpers;

namespace NitroController.Core.Audio;

public sealed record DtsPresetOption(string Key, string Label)
{
    public override string ToString() => Label;
}

public sealed record DtsAudioState(
    string FriendlyName,
    string CurrentKey,
    string OutputSuffix,
    IReadOnlyList<DtsPresetOption> AvailablePresets,
    bool IsDefaultEndpoint,
    string DefaultEndpointName)
{
    public string OutputLabel =>
        OutputSuffix.Contains("Headphone", StringComparison.OrdinalIgnoreCase) ? "Headphones"
        : OutputSuffix.Contains("External", StringComparison.OrdinalIgnoreCase) ? "External Output"
        : "Built-in Speakers";

    public string CurrentLabel => DtsTrueHarmonyController.LabelFor(CurrentKey);
}

/// <summary>
/// Direct COM controller for DTS:X Ultra / Acer TrueHarmony (DTS APO4).
/// Reads and applies operating-mode presets directly on the active audio endpoint
/// without requiring Acer background services, and verifies every write via readback.
/// </summary>
public static class DtsTrueHarmonyController
{
    private const string Clsid = "0113592D-0FDC-481F-88C8-294E28635456";
    private const string OperatingModeControlName = "APO4-Operating Mode";
    private const string AutomaticKey = "APO4-Automatic";

    public static readonly IReadOnlyList<DtsPresetOption> KnownPresets =
    [
        new("APO4-Automatic", "Automatic"),
        new("APO4-Music", "Music"),
        new("APO4-Voice", "Voice"),
        new("APO4-Movie", "Movies"),
        new("APO4-Game1", "Strategy"),
        new("APO4-Game2", "RPG"),
        new("APO4-Game3", "Shooter"),
        new("APO4-Custom Audio", "Custom Audio"),
        new("APO4-Off", "Off")
    ];

    public static string LabelFor(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return "Unknown";
        foreach (var preset in KnownPresets)
        {
            if (string.Equals(preset.Key, key, StringComparison.OrdinalIgnoreCase))
                return preset.Label;
        }
        return key.Replace("APO4-", string.Empty, StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsInstalled() => FindControllerDirectory() is not null;

    public static bool IsDtsServiceStoppedOrDisabled(out string statusLabel)
    {
        statusLabel = string.Empty;
        try
        {
            using var sc = new System.ServiceProcess.ServiceController("DtsApo4Service");
            statusLabel = sc.Status.ToString();
            return sc.Status != System.ServiceProcess.ServiceControllerStatus.Running;
        }
        catch
        {
            return false;
        }
    }

    public static bool TryEnableAndStartDtsService(out string message)
    {
        try
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\DtsApo4Service"))
            {
                if (key is null)
                {
                    message = "DtsApo4Service is not installed on this system.";
                    return false;
                }
            }

            using var sc = new System.ServiceProcess.ServiceController("DtsApo4Service");
            if (sc.StartType == System.ServiceProcess.ServiceStartMode.Disabled)
            {
                // Windows reads the registry value only at boot, so a disabled service would still refuse to start.
                using var service = sc.ServiceHandle;
                if (!ChangeServiceConfig(service, ServiceNoChange, ServiceAutoStart, ServiceNoChange,
                        null, null, IntPtr.Zero, null, null, null, null))
                    throw new System.ComponentModel.Win32Exception();
            }
            if (sc.Status != System.ServiceProcess.ServiceControllerStatus.Running)
            {
                if (sc.Status != System.ServiceProcess.ServiceControllerStatus.StartPending)
                    sc.Start();
                sc.WaitForStatus(System.ServiceProcess.ServiceControllerStatus.Running, TimeSpan.FromSeconds(5));
            }
            message = "DTS APO4 service started.";
            return true;
        }
        catch (Exception ex)
        {
            message = $"Could not start DTS service: {ex.Message}";
            AppLogger.Log($"[DTS] {message}");
            return false;
        }
    }

    private const uint ServiceNoChange = 0xFFFFFFFF;
    private const uint ServiceAutoStart = 2;

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig(
        SafeHandle service, uint serviceType, uint startType, uint errorControl, string? binaryPath,
        string? loadOrderGroup, IntPtr tagId, string? dependencies, string? account, string? password, string? displayName);

    public static DtsAudioState? TryRead()
    {
        try
        {
            return RunSta(() => WithBestEndpoint((_, state) => (state, string.Empty)).State);
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[DTS] Read unavailable: {ex.Message}");
            return null;
        }
    }

    public static (bool Success, DtsAudioState? State, string Message) TrySetPreset(string presetKey)
    {
        if (string.IsNullOrWhiteSpace(presetKey))
            return (false, null, "Invalid DTS preset.");
        try
        {
            var (state, msg) = RunSta(() => WithBestEndpoint((ep, st) => SetOnEndpoint(ep, st, presetKey)));
            bool ok = state is not null && string.Equals(state.CurrentKey, presetKey, StringComparison.OrdinalIgnoreCase);
            return (ok, state, msg);
        }
        catch (Exception ex)
        {
            AppLogger.Log($"[DTS] SetPreset({presetKey}) failed: {ex.Message}");
            return (false, null, ex.Message);
        }
    }

    internal static bool TryParseModeName(string? modeName, out string baseName, out string suffix)
    {
        baseName = string.Empty;
        suffix = string.Empty;
        if (string.IsNullOrWhiteSpace(modeName)) return false;

        int colon = modeName.IndexOf(':');
        string rest = colon >= 0 ? modeName[(colon + 1)..] : modeName;
        int slash = rest.IndexOf('/');
        baseName = (slash >= 0 ? rest[..slash] : rest).Trim();
        suffix = slash >= 0 ? rest[(slash + 1)..].Trim() : string.Empty;
        return baseName.StartsWith("APO4-", StringComparison.OrdinalIgnoreCase);
    }

    private static string? FindControllerDirectory()
    {
        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey($@"CLSID\{{{Clsid}}}\InProcServer32");
            string? dll = key?.GetValue(null) as string;
            if (string.IsNullOrWhiteSpace(dll) || !File.Exists(dll)) return null;
            return Path.GetDirectoryName(dll);
        }
        catch { return null; }
    }

    private static (DtsAudioState? State, string Message) WithBestEndpoint(
        Func<IDTSEndpointInfo, DtsAudioState, (DtsAudioState?, string)> action)
    {
        string? controllerDir = FindControllerDirectory();
        if (controllerDir is null) return (null, "DTS APO4 is not installed.");

        var system = (IDTSAPOSystem)new DTSAPOSystemClass();
        try
        {
            if (system.InitializeSystem(controllerDir) != 0)
                return (null, "DTS APO4 failed to initialize.");
            if (system.EnumerateDTSEndpoints(out var endpoints) != 0 || endpoints is null)
                return (null, "No DTS audio endpoints found.");

            IDTSEndpointInfo? best = null;
            DtsAudioState? bestState = null;
            int bestScore = -1;
            var (defaultName, defaultGuid) = GetDefaultRenderEndpoint();

            try
            {
                while (endpoints.Next(out var ep) == 0 && ep is not null)
                {
                    DtsAudioState? state;
                    try
                    {
                        state = ReadEndpoint(ep, defaultName, defaultGuid);
                    }
                    catch
                    {
                        CoreAudioInterop.SafeReleaseComObject(ep);
                        throw;
                    }
                    if (state is null)
                    {
                        CoreAudioInterop.SafeReleaseComObject(ep);
                        continue;
                    }

                    int score = ScoreEndpoint(state);
                    if (score <= bestScore)
                    {
                        CoreAudioInterop.SafeReleaseComObject(ep);
                        continue;
                    }

                    if (best is not null) CoreAudioInterop.SafeReleaseComObject(best);
                    best = ep;
                    bestState = state;
                    bestScore = score;
                }
            }
            catch
            {
                if (best is not null)
                {
                    CoreAudioInterop.SafeReleaseComObject(best);
                    best = null;
                }
                throw;
            }
            finally
            {
                CoreAudioInterop.SafeReleaseComObject(endpoints);
            }

            if (best is null || bestState is null)
                return (null, "No usable DTS audio endpoint found.");

            try { return action(best, bestState); }
            finally { CoreAudioInterop.SafeReleaseComObject(best); }
        }
        finally
        {
            Marshal.ReleaseComObject(system);
        }
    }

    private static int ScoreEndpoint(DtsAudioState state)
    {
        int score = 1;
        if (state.IsDefaultEndpoint) score += 100;
        if (!string.IsNullOrWhiteSpace(state.OutputSuffix)) score += 2;
        if (state.FriendlyName.Contains("Speaker", StringComparison.OrdinalIgnoreCase)) score += 3;
        if (state.OutputSuffix.Contains("Internal", StringComparison.OrdinalIgnoreCase)) score += 2;
        return score;
    }

    private static DtsAudioState? ReadEndpoint(IDTSEndpointInfo endpoint, string? defaultName, string? defaultGuid)
    {
        endpoint.FriendlyName(out string friendly);
        endpoint.RegistryPath(out string registryPath);
        if (endpoint.GetMode(out var current) != 0 || current is null) return null;

        string? currentName;
        string? controlValue;
        try
        {
            current.Name(out currentName);
            controlValue = ReadOperatingModeControl(current);
        }
        finally
        {
            Marshal.ReleaseComObject(current);
        }

        if (!TryParseModeName(currentName, out string modeBase, out string suffix) || modeBase.Length == 0)
            return null;

        bool automaticSupported = TryParseModeName(controlValue, out string controlBase, out _);
        string currentKey = automaticSupported ? controlBase : modeBase;

        var discovered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (endpoint.GetOpModeEnumerator(out var modes) == 0 && modes is not null)
        {
            try
            {
                while (modes.Next(out var mode) == 0 && mode is not null)
                {
                    try
                    {
                        mode.Name(out string name);
                        if (TryParseModeName(name, out string candidate, out _) && candidate.Length > 0)
                            discovered.Add(candidate);
                    }
                    finally { Marshal.ReleaseComObject(mode); }
                }
            }
            finally { Marshal.ReleaseComObject(modes); }
        }

        if (automaticSupported) discovered.Add(AutomaticKey);
        if (discovered.Count == 0) return null;

        var ordered = KnownPresets
            .Where(p => discovered.Contains(p.Key))
            .ToList();
        foreach (string extra in discovered.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
        {
            if (!ordered.Any(p => string.Equals(p.Key, extra, StringComparison.OrdinalIgnoreCase)))
                ordered.Add(new DtsPresetOption(extra, LabelFor(extra)));
        }

        string? epGuid = ExtractGuid(registryPath);
        bool isDefault = epGuid is not null && defaultGuid is not null
            && string.Equals(epGuid.Trim('{', '}'), defaultGuid.Trim('{', '}'), StringComparison.OrdinalIgnoreCase);

        return new DtsAudioState(
            FriendlyName: friendly ?? "Speakers",
            CurrentKey: currentKey,
            OutputSuffix: suffix,
            AvailablePresets: ordered,
            IsDefaultEndpoint: isDefault,
            DefaultEndpointName: defaultName ?? string.Empty);
    }

    private static (DtsAudioState? State, string Message) SetOnEndpoint(
        IDTSEndpointInfo endpoint,
        DtsAudioState state,
        string presetKey)
    {
        var (defaultName, defaultGuid) = GetDefaultRenderEndpoint();
        string suffix = string.IsNullOrWhiteSpace(state.OutputSuffix) ? "APO4-Internal Stereo" : state.OutputSuffix;

        if (string.Equals(presetKey, AutomaticKey, StringComparison.OrdinalIgnoreCase))
        {
            if (!WriteOperatingModeControl(endpoint, AutomaticKey))
                return (null, "Automatic preset is not supported on this output.");
            ForceApoReload(endpoint);
            var afterAuto = ReadEndpoint(endpoint, defaultName, defaultGuid);
            return afterAuto is not null && string.Equals(afterAuto.CurrentKey, AutomaticKey, StringComparison.OrdinalIgnoreCase)
                ? (afterAuto, $"DTS: Automatic ({afterAuto.OutputLabel})")
                : (afterAuto ?? state, "DTS did not confirm Automatic mode.");
        }

        IDTSOperatingMode? target = null;
        IDTSOperatingMode? fallback = null;
        try
        {
            if (endpoint.GetOpModeEnumerator(out var modes) == 0 && modes is not null)
            {
                try
                {
                    while (modes.Next(out var mode) == 0 && mode is not null)
                    {
                        bool ownedByResult = false;
                        try
                        {
                            mode.Name(out string name);
                            if (TryParseModeName(name, out string modeBase, out string modeSuffix)
                                && string.Equals(modeBase, presetKey, StringComparison.OrdinalIgnoreCase))
                            {
                                if (target is null && string.Equals(modeSuffix, suffix, StringComparison.OrdinalIgnoreCase))
                                {
                                    target = mode;
                                    ownedByResult = true;
                                }
                                else if (fallback is null)
                                {
                                    fallback = mode;
                                    ownedByResult = true;
                                }
                            }
                        }
                        finally
                        {
                            if (!ownedByResult)
                                CoreAudioInterop.SafeReleaseComObject(mode);
                        }
                    }
                }
                finally { Marshal.ReleaseComObject(modes); }
            }

            target ??= fallback;
            if (target is null) return (null, $"Preset '{LabelFor(presetKey)}' not offered for this output.");

            int hr = endpoint.SetMode(target);
            if (hr != 0) return (null, $"DTS returned 0x{hr:X8}.");

            WriteOperatingModeControl(endpoint, presetKey);
            var after = ReadEndpoint(endpoint, defaultName, defaultGuid);
            if (after is not null && string.Equals(after.CurrentKey, presetKey, StringComparison.OrdinalIgnoreCase))
                return (after, $"DTS: {after.CurrentLabel} ({after.OutputLabel})");

            return (after ?? state, $"DTS did not confirm {LabelFor(presetKey)}.");
        }
        finally
        {
            if (target is not null) Marshal.ReleaseComObject(target);
            if (fallback is not null && !ReferenceEquals(fallback, target)) Marshal.ReleaseComObject(fallback);
        }
    }

    private static void ForceApoReload(IDTSEndpointInfo endpoint)
    {
        try
        {
            if (endpoint is not IDTSEndpointInfo5 info) return;
            if (info.GetApoOnOff(out int on) != 0 || on == 0) return;
            bool disabled = false;
            try
            {
                if (info.SetApoOnOff(0) == 0)
                {
                    disabled = true;
                    Thread.Sleep(100);
                }
            }
            finally
            {
                if (disabled) info.SetApoOnOff(1);
            }
        }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }

    private static string? ReadOperatingModeControl(IDTSOperatingMode mode)
    {
        using var handle = OpenOperatingModeControl(mode);
        if (handle is null) return null;
        return handle.Value.GetStrValue(out string value) == 0 ? value : null;
    }

    private static bool WriteOperatingModeControl(IDTSEndpointInfo endpoint, string value)
    {
        if (endpoint.GetMode(out var mode) != 0 || mode is null) return false;
        try
        {
            using var handle = OpenOperatingModeControl(mode);
            return handle is not null && handle.Value.SetStrValue(value) == 0;
        }
        finally { Marshal.ReleaseComObject(mode); }
    }

    private static ControlHandle? OpenOperatingModeControl(IDTSOperatingMode mode)
    {
        if (mode.DTSAPOControlEnumerator(0, out IntPtr ptr) != 0 || ptr == IntPtr.Zero)
            return null;

        object? rawObj = null;
        try
        {
            rawObj = Marshal.GetObjectForIUnknown(ptr);
        }
        finally
        {
            Marshal.Release(ptr);
        }

        if (rawObj is not IDTSAPOControlEnumerator2 enumerator)
        {
            CoreAudioInterop.SafeReleaseComObject(rawObj);
            return null;
        }

        try
        {
            if (enumerator.GetControlFromName(OperatingModeControlName, out var control) != 0 || control is null)
            {
                CoreAudioInterop.SafeReleaseComObject(enumerator);
                return null;
            }
            return new ControlHandle(control, enumerator);
        }
        catch
        {
            CoreAudioInterop.SafeReleaseComObject(enumerator);
            throw;
        }
    }

    private static string? ExtractGuid(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        int open = path.LastIndexOf('{');
        return open >= 0 ? path[open..].Trim() : null;
    }

    private static (string? Name, string? Guid) GetDefaultRenderEndpoint()
    {
        try
        {
            var enumerator = (CoreAudioInterop.IMMDeviceEnumerator)new CoreAudioInterop.MMDeviceEnumeratorClass();
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(CoreAudioInterop.ERender, CoreAudioInterop.EConsole, out var device) != 0 || device is null)
                    return (null, null);
                try
                {
                    if (device.GetId(out string id) != 0 || string.IsNullOrWhiteSpace(id)) return (null, null);
                    string? guid = ExtractGuid(id);
                    if (guid is null) return (null, null);
                    using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Render\{guid}\Properties");
                    string? name = key?.GetValue("{a45c254e-df1c-4efd-8020-67d146a850e0},2") as string;
                    string? devName = key?.GetValue("{b3f8fa53-0004-438e-9003-51a46e139bfc},6") as string;
                    string? friendly = name is null ? devName : devName is null ? name : $"{name} ({devName})";
                    return (friendly, guid);
                }
                finally { CoreAudioInterop.SafeReleaseComObject(device); }
            }
            finally { CoreAudioInterop.SafeReleaseComObject(enumerator); }
        }
        catch { return (null, null); }
    }

    private static readonly object StaWorkerLock = new();
    private static System.Collections.Concurrent.BlockingCollection<Action>? _staQueue;
    private static Thread? _staThread;

    private static System.Collections.Concurrent.BlockingCollection<Action> EnsureStaWorker()
    {
        lock (StaWorkerLock)
        {
            if (_staQueue is not null && _staThread is { IsAlive: true })
                return _staQueue;

            var queue = new System.Collections.Concurrent.BlockingCollection<Action>();
            var thread = new Thread(() =>
            {
                foreach (var work in queue.GetConsumingEnumerable())
                {
                    try { work(); } catch (Exception ignored) { AppLogger.Ignored(ignored); }
                }
            })
            { IsBackground = true, Name = "NitroController_DTS_STA_Worker" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            _staQueue = queue;
            _staThread = thread;
            return queue;
        }
    }

    private static T RunSta<T>(Func<T> action)
    {
        var queue = EnsureStaWorker();
        T result = default!;
        Exception? error = null;
        using var done = new ManualResetEventSlim(false);
        int cancelled = 0;

        queue.Add(() =>
        {
            if (Volatile.Read(ref cancelled) != 0) return;
            try { result = action(); }
            catch (Exception ex) { error = ex; }
            finally
            {
                try { done.Set(); } catch (ObjectDisposedException) { }
            }
        });

        // Setting a preset reads the endpoint twice at about 2 s each; the helper must not quit halfway.
        if (!done.Wait(TimeSpan.FromSeconds(10)))
        {
            Volatile.Write(ref cancelled, 1);
            throw new TimeoutException("DTS APO4 controller timed out.");
        }
        if (error is not null)
            throw new InvalidOperationException(error.Message, error);
        return result;
    }

    private sealed class ControlHandle(IDTSAPOControl2 value, object owner) : IDisposable
    {
        public IDTSAPOControl2 Value { get; } = value;
        public void Dispose()
        {
            Marshal.ReleaseComObject(Value);
            Marshal.ReleaseComObject(owner);
        }
    }

    [ComImport, Guid(Clsid)] private class DTSAPOSystemClass { }

    [ComImport, Guid("b0fe726b-d73c-4762-afb2-cf80a3df8515"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDTSAPOSystem
    {
        [PreserveSig] int EnumerateDTSEndpoints(out IDTSEndpointEnumerator epEnum);
        [PreserveSig] int InitializeSystem([MarshalAs(UnmanagedType.BStr)] string apoPath);
    }

    [ComImport, Guid("e8361eaf-0bfe-4a6b-b0db-4ebea2f9e8fc"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDTSEndpointEnumerator
    {
        [PreserveSig] int Next(out IDTSEndpointInfo device);
        [PreserveSig] int Reset();
        [PreserveSig] int GetEndpointFromDevice([MarshalAs(UnmanagedType.BStr)] string deviceId, out IDTSEndpointInfo device);
    }

    [ComImport, Guid("3f120a03-8348-4b25-a0ba-7350a28748fa"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDTSEndpointInfo
    {
        [PreserveSig] int FriendlyName([MarshalAs(UnmanagedType.BStr)] out string friendlyName);
        [PreserveSig] int ConfigFile([MarshalAs(UnmanagedType.BStr)] out string configFile);
        [PreserveSig] int RegistryPath([MarshalAs(UnmanagedType.BStr)] out string registryPath);
        [PreserveSig] int GetOpModeEnumerator(out IDTSAPOOpModeEnumerator e);
        [PreserveSig] int SetDefault();
        [PreserveSig] int SetMode([MarshalAs(UnmanagedType.Interface)] IDTSOperatingMode mode);
        [PreserveSig] int GetMode(out IDTSOperatingMode mode);
    }

    [ComImport, Guid("d455ec58-c868-4dd5-951d-70b4bd6e2d38"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDTSAPOOpModeEnumerator
    {
        [PreserveSig] int Next(out IDTSOperatingMode opMode);
    }

    [ComImport, Guid("2a6fd46b-3d43-4b41-82dd-dd5daa0debcb"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDTSOperatingMode
    {
        [PreserveSig] int DTSAPOControlEnumerator(int type, out IntPtr controlEnumerator);
        [PreserveSig] int Name([MarshalAs(UnmanagedType.BStr)] out string name);
        [PreserveSig] int RestoreDefaults();
        [PreserveSig] int GetApoEnable(out int value);
        [PreserveSig] int SetApoEnable(int value);
        [PreserveSig] int GetAutoContentModeEnable(out int value);
        [PreserveSig] int SetAutoContentModeEnable(int value);
    }

    [ComImport, Guid("00b60358-499c-489d-881c-0d10da751c8f"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDTSAPOControlEnumerator2
    {
        [PreserveSig] int Next(out IDTSAPOControl2 control);
        [PreserveSig] int GetControlFromName([MarshalAs(UnmanagedType.BStr)] string name, out IDTSAPOControl2 control);
    }

    [ComImport, Guid("a128945a-0990-4156-b00c-dbadba10065e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDTSAPOControl2
    {
        [PreserveSig] int DisplayValue([MarshalAs(UnmanagedType.BStr)] out string value);
        [PreserveSig] int Scale(out int scale);
        [PreserveSig] int MinValue(out int value);
        [PreserveSig] int MaxValue(out int value);
        [PreserveSig] int GetValue(out int value);
        [PreserveSig] int SetValue(int value);
        [PreserveSig] int GetStrValue([MarshalAs(UnmanagedType.BStr)] out string value);
        [PreserveSig] int SetStrValue([MarshalAs(UnmanagedType.BStr)] string value);
    }

    [ComImport, Guid("aa88198d-eb90-46ea-81c0-3dfa18a573e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDTSEndpointInfo5
    {
        [PreserveSig] int FriendlyName([MarshalAs(UnmanagedType.BStr)] out string value);
        [PreserveSig] int ConfigFile([MarshalAs(UnmanagedType.BStr)] out string value);
        [PreserveSig] int RegistryPath([MarshalAs(UnmanagedType.BStr)] out string value);
        [PreserveSig] int GetOpModeEnumerator(out IntPtr enumerator);
        [PreserveSig] int SetDefault();
        [PreserveSig] int SetMode([MarshalAs(UnmanagedType.Interface)] IDTSOperatingMode mode);
        [PreserveSig] int GetMode(out IDTSOperatingMode mode);
        [PreserveSig] int GetConfig(out int config);
        [PreserveSig] int SetConfig(int config);
        [PreserveSig] int ConfigEnum(out IntPtr enumerator);
        [PreserveSig] int EndpointProp(int prop, out ulong value);
        [PreserveSig] int GetIntelInterface(out IntPtr dsp);
        [PreserveSig] int GetAmdInterface(out IntPtr dsp);
        [PreserveSig] int HeadsetConnected(out int connected);
        [PreserveSig] int GetDspOffloadPlatType(out int platform);
        [PreserveSig] int GetApoOnOff(out int value);
        [PreserveSig] int SetApoOnOff(int value);
        [PreserveSig] int IsCapxApoInstalled(out int value);
        [PreserveSig] int SetTuningMode(int value);
    }
}
