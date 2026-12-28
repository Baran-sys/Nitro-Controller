using System;
using System.IO;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace NitroController
{
    /// <summary>
    /// The chassis Mode / Turbo button on PHN16 reports as a raw HID input on
    /// ACPI\1025174B (often collection COL05, report 04 85 FF). It is not a
    /// normal WM_KEYDOWN and often never reaches APGeEvent. Opening that HID
    /// path is how Nitro-Controller takes control of the key.
    /// </summary>
    public sealed class HidModeKeyWatcher : IDisposable
    {
        public const string AcerEcHardwareId = "1025174B";
        private const uint GenericRead = 0x80000000;
        private const uint GenericWrite = 0x40000000;
        private const uint FileShareReadWrite = 3;
        private const uint OpenExisting = 3;
        private const uint FileFlagOverlapped = 0x40000000;
        private const int UniqueReportCap = 48;

        public enum HotkeyKind
        {
            None = 0,
            Mode = 1,
            BrightnessDown = 2,
            BrightnessUp = 3
        }

        private readonly Action _onModeKeyPressed;
        private readonly Action<int>? _onBrightnessDelta;
        private readonly CancellationTokenSource _cts = new();
        private readonly HashSet<string> _seenReports = new(StringComparer.Ordinal);
        private long _lastModeMs = -1000;
        private long _lastBrightnessMs = -1000;
        private int _activeReaders;
        private Action<string>? _keyLearnCallback;
        private volatile bool _disposed;

        private static volatile string? _customModeKeyHidHex;

        /// <summary>
        /// Optional user-learned HID report hex signature (e.g. "04 85 FF" or compact "0485FF")
        /// that will be classified as <see cref="HotkeyKind.Mode"/>.
        /// </summary>
        public static string? CustomModeKeyHidHex
        {
            get => _customModeKeyHidHex;
            set => _customModeKeyHidHex = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        /// <summary>Collections being read, without those Windows refused or that went away for good.</summary>
        public int ActiveReaderCount => Volatile.Read(ref _activeReaders);

        /// <summary>True while a one-shot Key Learn capture session is active.</summary>
        public bool IsLearningKey => Volatile.Read(ref _keyLearnCallback) != null;

        /// <summary>
        /// Starts a one-shot Key Learn session. The next non-empty, non-0xA0 HID report
        /// received on any monitored collection is formatted with <see cref="FormatReportHex"/>,
        /// delivered to <paramref name="onCaptured"/>, and suppressed from triggering Mode switching.
        /// </summary>
        public void BeginKeyLearn(Action<string> onCaptured)
        {
            ArgumentNullException.ThrowIfNull(onCaptured);
            Interlocked.Exchange(ref _keyLearnCallback, onCaptured);
        }

        /// <summary>Cancels any active Key Learn capture session.</summary>
        public void CancelKeyLearn()
        {
            Interlocked.Exchange(ref _keyLearnCallback, null);
        }

        public HidModeKeyWatcher(Action onModeKeyPressed, Action<int>? onBrightnessDelta = null)
        {
            _onModeKeyPressed = onModeKeyPressed ?? throw new ArgumentNullException(nameof(onModeKeyPressed));
            _onBrightnessDelta = onBrightnessDelta;
            var token = _cts.Token;
            int readers = 0;
            foreach (string path in EnumerateAcerEcHidPaths())
            {
                readers++;
                Interlocked.Increment(ref _activeReaders);
                _ = Task.Run(() => ReadLoopAsync(path, token));
            }
            if (readers == 0)
                AppLogger.Log("TurboKey: no 1025174B HID collections found for the chassis Mode key.");
        }

        internal static IEnumerable<string> EnumerateAcerEcHidPaths()
        {
            foreach (string path in EnekRgbClient.EnumerateAllHidPaths())
            {
                if (path.IndexOf(AcerEcHardwareId, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                // Wireless-radio collection is not the Mode key.
                if (path.IndexOf("COL08", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                // Keyboard/mouse class interfaces (…\kbd, …\mou) are exclusive to
                // Windows. CreateFile GENERIC_READ returns ERROR_ACCESS_DENIED (5)
                // even as admin; a reboot does not change that. COL05 on PHN16S is
                // one of those. Mode/Turbo still arrives via APGeEvent and the
                // low-level keyboard hook (scan 0x85).
                if (IsWindowsExclusiveHidPath(path))
                    continue;
                yield return path;
            }
        }

        public static bool IsWindowsExclusiveHidPath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return false;
            return path.EndsWith(@"\kbd", StringComparison.OrdinalIgnoreCase)
                || path.EndsWith(@"\mou", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Formats up to the first 8 bytes of a HID report as uppercase space-separated hex
        /// (e.g. "04 85 FF"), trimming trailing 0x00 padding bytes while keeping at least 1 byte
        /// whenever <paramref name="length"/> is positive.
        /// </summary>
        public static string FormatReportHex(byte[] buffer, int length)
        {
            if (buffer == null || length <= 0 || buffer.Length == 0)
                return string.Empty;

            int cap = Math.Min(Math.Min(length, buffer.Length), 8);
            int trimmedLen = cap;
            while (trimmedLen > 1 && buffer[trimmedLen - 1] == 0x00)
                trimmedLen--;

            var chars = new char[trimmedLen * 3 - 1];
            for (int i = 0; i < trimmedLen; i++)
            {
                byte b = buffer[i];
                int offset = i * 3;
                chars[offset] = GetHex(b >> 4);
                chars[offset + 1] = GetHex(b & 0xF);
                if (i + 1 < trimmedLen)
                    chars[offset + 2] = ' ';
            }
            return new string(chars);
        }

        /// <summary>
        /// Returns true when <paramref name="customHex"/> is a valid non-empty hex byte sequence
        /// (space-separated like "04 85 FF" or compact like "0485FF") matching the normalized
        /// report bytes in <paramref name="buffer"/>[..<paramref name="length"/>].
        /// Reports on the 0xA0 feature channel are never matched.
        /// </summary>
        public static bool MatchesCustomModeKeyReport(byte[] buffer, int length, string? customHex)
        {
            if (buffer == null || length <= 0 || buffer.Length == 0 || string.IsNullOrWhiteSpace(customHex))
                return false;
            if (buffer[0] == 0xA0)
                return false;
            if (!TryParseNormalizedHexBytes(customHex, out byte[] expected) || expected.Length == 0)
                return false;
            if (expected[0] == 0xA0)
                return false;

            int cap = Math.Min(Math.Min(length, buffer.Length), 8);
            int reportLen = cap;
            while (reportLen > 1 && buffer[reportLen - 1] == 0x00)
                reportLen--;

            int expectedLen = expected.Length;
            while (expectedLen > 1 && expected[expectedLen - 1] == 0x00)
                expectedLen--;

            if (reportLen != expectedLen)
                return false;

            for (int i = 0; i < expectedLen; i++)
            {
                if (buffer[i] != expected[i])
                    return false;
            }
            return true;
        }

        private static bool TryParseNormalizedHexBytes(string hex, out byte[] bytes)
        {
            bytes = Array.Empty<byte>();
            Span<char> nibbles = stackalloc char[32];
            int count = 0;
            for (int i = 0; i < hex.Length; i++)
            {
                char c = hex[i];
                if (char.IsWhiteSpace(c) || c == '-' || c == ':')
                    continue;
                if (count >= nibbles.Length)
                    return false;
                if (!Uri.IsHexDigit(c))
                    return false;
                nibbles[count++] = c;
            }

            if (count < 2 || (count & 1) != 0)
                return false;

            int byteCount = count / 2;
            if (byteCount > 8)
                return false;

            var parsed = new byte[byteCount];
            for (int i = 0; i < byteCount; i++)
            {
                int hi = ParseHexNibble(nibbles[i * 2]);
                int lo = ParseHexNibble(nibbles[i * 2 + 1]);
                parsed[i] = (byte)((hi << 4) | lo);
            }
            bytes = parsed;
            return true;
        }

        private static int ParseHexNibble(char c) => c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'A' and <= 'F' => c - 'A' + 10,
            >= 'a' and <= 'f' => c - 'a' + 10,
            _ => -1
        };

        public static HotkeyKind ClassifyReport(byte[] buffer, int length)
        {
            if (buffer == null || length <= 0 || buffer.Length == 0)
                return HotkeyKind.None;
            // Feature/command channel for lighting and EC misc — never a key press.
            if (buffer[0] == 0xA0)
                return HotkeyKind.None;

            if (MatchesCustomModeKeyReport(buffer, length, CustomModeKeyHidHex))
                return HotkeyKind.Mode;

            if (length < 2)
                return HotkeyKind.None;

            byte id = buffer[0];
            byte payload = buffer[1];

            // Fn+F11 / Fn+F12 and keyboard brightness events:
            // Check brightness FIRST so brightness reports are never misinterpreted as Mode.
            bool vendorKey = id == 0x04 && length >= 3 && buffer[2] == 0xFF;
            if (vendorKey && payload is 0x11 or 0x1A or 0x44 or 0x57 or 0x78 or 0x7A or 0x7D or 0x8B or 0xC5)
                return HotkeyKind.BrightnessDown;
            if (vendorKey && payload is 0x12 or 0x1B or 0x45 or 0x58 or 0x07 or 0x79 or 0x7C or 0x8C or 0xC4)
                return HotkeyKind.BrightnessUp;

            // Consumer-control collection: Keyboard Brightness Decrement/Increment.
            if (id is 0x01 or 0x03 && length <= 8)
            {
                if (payload is 0x11 or 0x1A or 0x7A or 0x8B or 0xC5)
                    return HotkeyKind.BrightnessDown;
                if (payload is 0x12 or 0x1B or 0x79 or 0x8C or 0xC4)
                    return HotkeyKind.BrightnessUp;
            }

            if (length <= 8)
            {
                if (ContainsByte(buffer, length, 0x7A) || ContainsByte(buffer, length, 0x11) || ContainsByte(buffer, length, 0x7D))
                    return HotkeyKind.BrightnessDown;
                if (ContainsByte(buffer, length, 0x79) || ContainsByte(buffer, length, 0x12) || ContainsByte(buffer, length, 0x7C))
                    return HotkeyKind.BrightnessUp;
            }

            // PHN16-73 / PHN16S: report ID 0x04, payload 0x85 0xFF
            if (id == 0x04 && payload == 0x85)
                return HotkeyKind.Mode;
            if (length >= 3 && id == 0x04 && payload == 0x05 && buffer[2] == 1)
                return HotkeyKind.Mode;
            for (int i = 0; i < length - 1; i++)
            {
                if (buffer[i] == 0x85 && buffer[i + 1] == 0xFF)
                    return HotkeyKind.Mode;
            }

            return HotkeyKind.None;
        }

        private static bool ContainsByte(byte[] buffer, int length, byte value)
        {
            for (int i = 1; i < length; i++)
            {
                if (buffer[i] == value)
                    return true;
            }
            return false;
        }

        /// <summary>Waits between tries to reopen a collection that went away, for example across sleep.</summary>
        internal static readonly int[] ReopenDelaysMs = [250, 1000, 2000, 5000, 15000, 30000, 60000];

        private async Task ReadLoopAsync(string path, CancellationToken token)
        {
            try
            {
                await KeepReadingAsync(
                    () => ReadUntilLostAsync(path, token),
                    delayMs => Task.Delay(delayMs, token),
                    token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                AppLogger.Log($"TurboKey: HID reader failed on '{path}': {ex.Message}");
            }
            finally { Interlocked.Decrement(ref _activeReaders); }
        }

        internal enum ReadOutcome { NeverOpened, LostSilent, LostAfterReports }

        /// <summary>
        /// Reopens a collection that was lost. Gives up at once on one that never opened (Windows keeps some
        /// for itself), and after the last delay on one that stays away.
        /// </summary>
        internal static async Task KeepReadingAsync(
            Func<Task<ReadOutcome>> readUntilLost, Func<int, Task> delay, CancellationToken token)
        {
            bool opened = false;
            int attempt = 0;
            while (!token.IsCancellationRequested)
            {
                ReadOutcome outcome = await readUntilLost().ConfigureAwait(false);
                if (outcome == ReadOutcome.NeverOpened && !opened) return;
                opened = true;
                if (outcome == ReadOutcome.LostAfterReports) attempt = 0;
                if (attempt >= ReopenDelaysMs.Length || token.IsCancellationRequested) return;
                await delay(ReopenDelaysMs[attempt++]).ConfigureAwait(false);
            }
        }

        private async Task<ReadOutcome> ReadUntilLostAsync(string path, CancellationToken token)
        {
            AppLogger.Log($"TurboKey: opening HID Mode key path '{path}'.");
            using SafeFileHandle handle = CreateFile(
                path,
                GenericRead | GenericWrite,
                FileShareReadWrite,
                IntPtr.Zero,
                OpenExisting,
                FileFlagOverlapped,
                IntPtr.Zero);
            if (!handle.IsInvalid)
                return await PumpReportsAsync(path, handle, token).ConfigureAwait(false);

            using SafeFileHandle readOnly = CreateFile(
                path, GenericRead, FileShareReadWrite, IntPtr.Zero,
                OpenExisting, FileFlagOverlapped, IntPtr.Zero);
            if (!readOnly.IsInvalid)
                return await PumpReportsAsync(path, readOnly, token).ConfigureAwait(false);

            int err = Marshal.GetLastWin32Error();
            if (err != 5)
                AppLogger.Log($"TurboKey: HID '{ShortCollection(path)}' unavailable (Win32 {err}).");
            return ReadOutcome.NeverOpened;
        }

        private async Task<ReadOutcome> PumpReportsAsync(string path, SafeFileHandle handle, CancellationToken token)
        {
            byte[] buffer = new byte[256];
            var outcome = ReadOutcome.LostSilent;
            try
            {
                using var stream = new FileStream(handle, FileAccess.Read, bufferSize: 1, isAsync: true);
                while (!token.IsCancellationRequested)
                {
                    // ReadAsync is completed by Windows I/O completion, or canceled
                    // on shutdown. No periodic wait or manually managed OVERLAPPED.
                    int read = await stream.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false);
                    if (read <= 0 || token.IsCancellationRequested || _disposed) break;
                    outcome = ReadOutcome.LostAfterReports;
                    HandleReport(path, buffer, read);
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested) AppLogger.Log($"TurboKey: HID reader lost '{path}': {ex.Message}");
            }
            return outcome;
        }

        private void HandleReport(string path, byte[] buffer, int read)
        {
            string hex = ToHex(buffer, read);
            lock (_seenReports)
            {
                if (_seenReports.Count < UniqueReportCap && _seenReports.Add(hex))
                    AppLogger.Log($"TurboKey: HID {ShortCollection(path)} report {hex}");
            }

            if (TryHandleKeyLearnReport(buffer, read))
                return;

            HotkeyKind kind = ClassifyReport(buffer, read);
            if (kind == HotkeyKind.Mode)
            {
                if (!TryTakeTurn(ref _lastModeMs, 80, Environment.TickCount64)) return;
                AppLogger.Log($"TurboKey: chassis Mode / Turbo HID report {hex}.");
                _onModeKeyPressed();
            }
            else if (kind != HotkeyKind.None && _onBrightnessDelta != null)
            {
                if (!TryTakeTurn(ref _lastBrightnessMs, 30, Environment.TickCount64)) return;
                int delta = kind == HotkeyKind.BrightnessUp ? 1 : -1;
                AppLogger.Log($"TurboKey: Fn brightness HID report {hex} delta={delta}.");
                _onBrightnessDelta(delta);
            }
        }

        /// <summary>
        /// Lets one of several collections reporting the same press through. Uses uptime, because a clock
        /// that Windows sets back would block the key until it catches up.
        /// </summary>
        internal static bool TryTakeTurn(ref long lastMs, int windowMs, long nowMs)
        {
            long last = Volatile.Read(ref lastMs);
            return nowMs - last >= windowMs && Interlocked.CompareExchange(ref lastMs, nowMs, last) == last;
        }

        private static string ShortCollection(string path)
        {
            int col = path.IndexOf("COL", StringComparison.OrdinalIgnoreCase);
            if (col < 0 || col + 5 > path.Length)
                return "1025174B";
            return path.Substring(col, 5);
        }

        private static string ToHex(byte[] buffer, int length)
        {
            var chars = new char[Math.Min(length, 16) * 3];
            int n = Math.Min(length, 16);
            for (int i = 0; i < n; i++)
            {
                byte b = buffer[i];
                chars[i * 3] = GetHex(b >> 4);
                chars[i * 3 + 1] = GetHex(b & 0xF);
                chars[i * 3 + 2] = i + 1 == n ? ' ' : ' ';
            }
            return new string(chars, 0, n * 3).TrimEnd();
        }

        private static char GetHex(int nibble) => (char)(nibble < 10 ? '0' + nibble : 'A' + (nibble - 10));

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern SafeFileHandle CreateFile(
            string lpFileName, uint dwDesiredAccess, uint dwShareMode,
            IntPtr lpSecurityAttributes, uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

        internal bool TryHandleKeyLearnReport(byte[] buffer, int length)
        {
            if (Volatile.Read(ref _keyLearnCallback) == null)
                return false;
            if (buffer == null || length <= 0 || buffer.Length == 0 || buffer[0] == 0xA0)
                return false;

            string capturedHex = FormatReportHex(buffer, length);
            if (string.IsNullOrEmpty(capturedHex))
                return false;

            var callback = Interlocked.Exchange(ref _keyLearnCallback, null);
            if (callback == null)
                return false;

            AppLogger.Log($"TurboKey: Key Learn captured HID report '{capturedHex}'.");
            try
            {
                callback(capturedHex);
            }
            catch (Exception ex)
            {
                AppLogger.Log($"TurboKey: Key Learn callback failed: {ex.Message}");
            }
            return true;
        }

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;
            Interlocked.Exchange(ref _keyLearnCallback, null);
            _cts.Cancel();
            _cts.Dispose();
        }
    }
}
