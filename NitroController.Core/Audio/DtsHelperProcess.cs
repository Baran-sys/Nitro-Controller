using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace NitroController.Core.Audio;

/// <summary>
/// Runs every DTS call in a short-lived copy of the app (<c>--dts read</c>, <c>--dts set &lt;preset&gt;</c>).
/// The vendor's dtscnt64.dll can abort the process it is loaded in (0xC0000409), which no try/catch
/// can stop; in the main app that would also end fan control.
/// </summary>
public static class DtsHelperProcess
{
    private const string Argument = "--dts";
    private const string ReplyPrefix = "DTS-REPLY ";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(12);
    private static readonly Lock Gate = new();

    internal sealed record Reply(bool Success, DtsAudioState? State, string Message);

    public static DtsAudioState? TryRead()
    {
        // A crash is random and reading changes nothing, so one retry is safe.
        var reply = Run(SelfStartInfo("read"), Timeout) ?? Run(SelfStartInfo("read"), Timeout);
        return reply?.State;
    }

    public static (bool Success, DtsAudioState? State, string Message) TrySetPreset(string presetKey)
    {
        var reply = Run(SelfStartInfo("set", presetKey), Timeout);
        AppLogger.Error($"[DTS] Set {presetKey}: {reply?.Message ?? "no answer"}");
        return reply is null
            ? (false, null, "The DTS audio driver stopped responding.")
            : (reply.Success, reply.State, reply.Message);
    }

    /// <summary>Child side. Returns false when the arguments are not a DTS request.</summary>
    public static bool TryHandle(string[] args, TextWriter output)
    {
        if (args.Length < 2 || !string.Equals(args[0], Argument, StringComparison.OrdinalIgnoreCase))
            return false;

        Reply reply;
        if (args[1] == "read")
        {
            var state = DtsTrueHarmonyController.TryRead();
            reply = new Reply(state is not null, state, string.Empty);
        }
        else if (args[1] == "set" && args.Length > 2)
        {
            var (success, state, message) = DtsTrueHarmonyController.TrySetPreset(args[2]);
            reply = new Reply(success, state, message);
        }
        else
        {
            reply = new Reply(false, null, "Unknown DTS request.");
        }

        output.WriteLine(ReplyPrefix + JsonSerializer.Serialize(reply));
        output.Flush();
        return true;
    }

    /// <summary>
    /// Only the app itself understands --dts; under "dotnet test" there is nothing to start. The file may have any
    /// name, such as the "NitroController (1).exe" a browser makes of a second download.
    /// </summary>
    internal static bool IsApp([System.Diagnostics.CodeAnalysis.NotNullWhen(true)] string? exe, string? entryAssembly) =>
        exe is not null
        && entryAssembly == "NitroController"
        && !Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase);

    private static ProcessStartInfo? SelfStartInfo(params string[] request)
    {
        string? exe = Environment.ProcessPath;
        if (!IsApp(exe, System.Reflection.Assembly.GetEntryAssembly()?.GetName().Name))
            return null;

        var info = new ProcessStartInfo(exe);
        info.ArgumentList.Add(Argument);
        foreach (string part in request) info.ArgumentList.Add(part);
        return info;
    }

    /// <summary>Starts the helper and returns its reply, or null when it crashed, hung or said nothing usable.</summary>
    internal static Reply? Run(ProcessStartInfo? info, TimeSpan timeout)
    {
        if (info is null) return null;
        info.UseShellExecute = false;
        info.CreateNoWindow = true;
        info.RedirectStandardOutput = true;
        info.StandardOutputEncoding = Encoding.UTF8;

        lock (Gate)
        {
            try
            {
                using var process = Process.Start(info);
                if (process is null) return null;

                Reply? reply = null;
                using var finished = new ManualResetEventSlim();
                process.OutputDataReceived += (_, e) =>
                {
                    if (e.Data is null) { SetQuietly(finished); return; }
                    if (e.Data.StartsWith(ReplyPrefix, StringComparison.Ordinal))
                        reply = TryParse(e.Data[ReplyPrefix.Length..]);
                };
                process.BeginOutputReadLine();

                bool inTime = finished.Wait(timeout) && process.WaitForExit(2000);
                if (!inTime) StopQuietly(process);
                if (reply is null)
                    AppLogger.Error($"[DTS] Helper {(inTime ? $"ended with 0x{process.ExitCode:X8}" : "timed out")} and gave no answer.");
                return reply;
            }
            catch (Exception ex)
            {
                AppLogger.Error($"[DTS] Helper could not run: {ex.Message}");
                return null;
            }
        }
    }

    /// <summary>A helper that ends by itself at this moment must not cost the answer it already gave.</summary>
    private static void StopQuietly(Process process)
    {
        try { process.Kill(entireProcessTree: true); }
        catch (Exception ignored) { AppLogger.Ignored(ignored); }
    }

    private static void SetQuietly(ManualResetEventSlim signal)
    {
        try { signal.Set(); }
        catch (ObjectDisposedException) { }
    }

    private static Reply? TryParse(string json)
    {
        try { return JsonSerializer.Deserialize<Reply>(json); }
        catch (JsonException) { return null; }
    }
}
