using System;
using System.Threading;

namespace NitroController.Helpers
{
    /// <summary>
    /// Last real key-down. Mouse movement and clicks do not update it.
    /// Also maps virtual-key codes to physical 4-zone keyboard columns for reactive typing effects.
    /// </summary>
    public static class KeyboardActivity
    {
        private static int _lastKeyTick = Environment.TickCount;

        public static uint LastKeyTick => unchecked((uint)Volatile.Read(ref _lastKeyTick));
        public static event Action? KeyDown;
        public static event Action<int>? KeyPressed;

        public static void NoteKeyDown(int vkCode = 0)
        {
            Volatile.Write(ref _lastKeyTick, Environment.TickCount);
            KeyDown?.Invoke();
            if (vkCode > 0)
                KeyPressed?.Invoke(vkCode);
        }

        /// <summary>
        /// Maps a Windows virtual-key code onto horizontal keyboard zone index 0 (left) .. 3 (right/numpad).
        /// </summary>
        public static int MapVkCodeToZone(int vkCode) => vkCode switch
        {
            // Zone 0: Left column (Esc, ~, 1-3, Tab, Q-E, Caps, A-D, LShift, Z-C, LCtrl, LWin, LAlt, F1-F3)
            0x1B or 0xC0 or 0x31 or 0x32 or 0x33 or 0x09 or 0x51 or 0x57 or 0x45
                or 0x14 or 0x41 or 0x53 or 0x44 or 0xA0 or 0x10 or 0x5A or 0x58 or 0x43
                or 0xA2 or 0x11 or 0x5B or 0xA4 or 0x12 or 0x70 or 0x71 or 0x72 => 0,

            // Zone 1: Center-left (4-6, R-Y, F-H, V-N, Space, F4-F6)
            0x34 or 0x35 or 0x36 or 0x52 or 0x54 or 0x59 or 0x46 or 0x47 or 0x48
                or 0x56 or 0x42 or 0x4E or 0x20 or 0x73 or 0x74 or 0x75 => 1,

            // Zone 2: Center-right (7-0, -, U-P, [, J-L, ;, ', M, ,, ., /, RAlt, RWin, F7-F10)
            0x37 or 0x38 or 0x39 or 0x30 or 0xBD or 0x55 or 0x49 or 0x4F or 0x50
                or 0xDB or 0x4A or 0x4B or 0x4C or 0xBA or 0xDE or 0x4D or 0xBC or 0xBE
                or 0xBF or 0xA5 or 0x5C or 0x76 or 0x77 or 0x78 or 0x79 => 2,

            // Zone 3: Right + Arrows + Numpad (=, Backspace, ], \, Enter, RShift, RCtrl, Arrows, Numpad, F11-F12)
            _ => 3
        };
    }
}
