using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;

namespace NitroController
{
    public static class AppLogger
    {
        public const long DefaultMaxFileSizeBytes = 5L * 1024L * 1024L;

        public static readonly string LogPath = Path.Combine(
            Core.Configuration.DataFolder.Current ?? LogDirectory(AppDomain.CurrentDomain.BaseDirectory, Environment.ProcessPath), "debug.log");
        public static string PreviousLogPath { get; } = Path.Combine(Path.GetDirectoryName(LogPath)!, "debug.prev.log");

        /// <summary>
        /// The released single file unpacks itself to %TEMP%\.net\name\hash and runs from there. A log in that folder
        /// is hard to find, changes place with every version and disappears when Windows cleans up.
        /// </summary>
        internal static string LogDirectory(string baseDirectory, string? processPath)
        {
            bool unpacked = baseDirectory.Contains(@"\.net\", StringComparison.OrdinalIgnoreCase);
            return unpacked && Path.GetDirectoryName(processPath) is { Length: > 0 } exeDirectory
                ? exeDirectory
                : baseDirectory;
        }

        private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
        private static readonly object LockObj = new();
        private static StreamWriter? _writer;

        private static readonly string[] DiagnosticTags =
        [
            "[DeviceVerify]",
            "TurboKey:",
            "[FanControl]",
            "[SafeQuietIdle]",
            "[FanWatchdog]",
            "[FanGuard]",
            "[SetPowerMode-Diag]",
            "[DirectEC]",
            "[PowerMode]",
            "[Startup]",
            "[AutoAdapt]",
            "[BootLighting]",
            "[Warning]",
            "WARN"
        ];

        public static void Log(string message)
        {
            if (!ShouldPersist(message))
                return;
            Write(message);
        }

        public static void Error(string message) => Write(message);

        private static readonly ConcurrentDictionary<(string File, int Line), byte> ReportedIgnored = new();

        /// <summary>
        /// Records an error the app deliberately carries on from. Each place in the code is written once
        /// per run, so a failure repeated by a fast loop leaves a trace without filling the log.
        /// </summary>
        public static void Ignored(
            Exception exception,
            [CallerFilePath] string file = "",
            [CallerLineNumber] int line = 0,
            [CallerMemberName] string member = "")
        {
            if (TryDescribeIgnored(exception, file, line, member, out string message))
                Write(message);
        }

        internal static bool TryDescribeIgnored(Exception exception, string file, int line, string member, out string message)
        {
            message = string.Empty;
            if (!ReportedIgnored.TryAdd((file, line), 0)) return false;
            message = $"[Ignored] {Path.GetFileName(file)}:{line} {member}: {exception.GetType().Name}: {exception.Message}";
            return true;
        }

        internal static bool ShouldPersist(string? message)
        {
            if (string.IsNullOrWhiteSpace(message))
                return false;

            if (IsErrorOrWarning(message))
                return true;

            foreach (string tag in DiagnosticTags)
            {
                if (message.Contains(tag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static bool IsErrorOrWarning(string message)
        {
            return message.Contains("error", StringComparison.OrdinalIgnoreCase)
                || message.Contains("fail", StringComparison.OrdinalIgnoreCase)
                || message.Contains("exception", StringComparison.OrdinalIgnoreCase)
                || message.Contains("warn", StringComparison.OrdinalIgnoreCase);
        }

        private static string FormatLogLine(string message)
            => $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {message}";

        private static void Write(string message)
        {
            if (string.IsNullOrEmpty(message))
                return;

            lock (LockObj)
            {
                try
                {
                    string logLine = FormatLogLine(message);
                    long incomingBytes = Utf8NoBom.GetByteCount(logLine) + Environment.NewLine.Length;

                    long currentLength = GetCurrentFileLength(LogPath, _writer);
                    if (currentLength > 0 && currentLength + incomingBytes > DefaultMaxFileSizeBytes)
                    {
                        _writer?.Dispose();
                        _writer = null;
                        RotateLogFile(LogPath, PreviousLogPath);
                    }

                    _writer ??= new StreamWriter(
                        new FileStream(LogPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete),
                        Utf8NoBom)
                    {
                        AutoFlush = true
                    };
                    // The DTS helper and CLI runs append to the same file; without this their lines get overwritten.
                    _writer.BaseStream.Seek(0, SeekOrigin.End);
                    _writer.WriteLine(logLine);
                    System.Diagnostics.Debug.Write(logLine);
                }
                catch
                {
                    // Ignore logging errors to prevent crashes
                }
            }
        }

        /// <summary>
        /// Internal helper allowing unit tests to exercise filtering and log rotation
        /// against an isolated file path and custom size threshold without writing 5 MB.
        /// </summary>
        internal static void LogToPath(
            string logPath,
            string previousLogPath,
            string message,
            long maxFileSizeBytes = DefaultMaxFileSizeBytes,
            bool bypassFilter = false)
        {
            if (string.IsNullOrEmpty(message))
                return;

            if (!bypassFilter && !ShouldPersist(message))
                return;

            long effectiveMaxBytes = maxFileSizeBytes > 0 ? maxFileSizeBytes : DefaultMaxFileSizeBytes;

            lock (LockObj)
            {
                try
                {
                    string? dir = Path.GetDirectoryName(logPath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        Directory.CreateDirectory(dir);

                    string logLine = FormatLogLine(message);
                    long incomingBytes = Utf8NoBom.GetByteCount(logLine) + Environment.NewLine.Length;

                    bool isDefaultLog = string.Equals(
                        Path.GetFullPath(logPath),
                        Path.GetFullPath(LogPath),
                        StringComparison.OrdinalIgnoreCase);

                    long currentLength = GetCurrentFileLength(logPath, isDefaultLog ? _writer : null);
                    if (currentLength > 0 && currentLength + incomingBytes > effectiveMaxBytes)
                    {
                        if (isDefaultLog)
                        {
                            _writer?.Dispose();
                            _writer = null;
                        }
                        RotateLogFile(logPath, previousLogPath);
                    }

                    using var fs = new FileStream(logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    using var sw = new StreamWriter(fs, Utf8NoBom);
                    sw.WriteLine(logLine);
                }
                catch
                {
                    // Ignore logging errors to prevent crashes
                }
            }
        }

        private static long GetCurrentFileLength(string logPath, StreamWriter? activeWriter)
        {
            if (activeWriter is not null)
            {
                activeWriter.Flush();
                return activeWriter.BaseStream.Length;
            }

            return File.Exists(logPath) ? new FileInfo(logPath).Length : 0L;
        }

        private static void RotateLogFile(string logPath, string previousLogPath)
        {
            if (!File.Exists(logPath))
                return;

            string? prevDir = Path.GetDirectoryName(previousLogPath);
            if (!string.IsNullOrEmpty(prevDir) && !Directory.Exists(prevDir))
                Directory.CreateDirectory(prevDir);

            try { File.Move(logPath, previousLogPath, overwrite: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The previous log is open elsewhere. Keep appending; the next write tries again.
            }
        }

        public static void Clear()
        {
            lock (LockObj)
            {
                try
                {
                    _writer?.Dispose();
                    _writer = null;
                    if (File.Exists(LogPath))
                    {
                        File.Delete(LogPath);
                    }
                    if (File.Exists(PreviousLogPath))
                    {
                        File.Delete(PreviousLogPath);
                    }
                }
                catch { }
            }
        }
    }
}
