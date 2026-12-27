namespace NitroController.Frontend.Services;

internal enum TrayAction { None, Open, ShowMenu }

/// <summary>What a notification from the tray icon asks for.</summary>
internal static class TrayMessages
{
    private const uint WmLButtonUp = 0x0202;
    private const uint WmLButtonDblClk = 0x0203;
    private const uint WmRButtonUp = 0x0205;
    private const uint WmContextMenu = 0x007B;
    private const uint NinKeySelect = 0x0401; // Enter or Space on the focused icon

    /// <summary>
    /// The modern protocol reports a right click twice, as a button release and as a menu request. Only the
    /// second also comes from the keyboard, so the first is used with the old protocol alone.
    /// </summary>
    public static TrayAction Read(uint message, bool modern) => message switch
    {
        WmLButtonUp or WmLButtonDblClk or NinKeySelect => TrayAction.Open,
        WmContextMenu => TrayAction.ShowMenu,
        WmRButtonUp when !modern => TrayAction.ShowMenu,
        _ => TrayAction.None
    };

    /// <summary>Screen position of the icon in the modern protocol; monitors to the left are negative.</summary>
    public static (int X, int Y) Anchor(nint wParam) => ((short)(wParam & 0xFFFF), (short)((wParam >> 16) & 0xFFFF));
}
