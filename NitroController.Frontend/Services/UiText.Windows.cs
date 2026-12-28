using System.Runtime.CompilerServices;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    // Window messages that no other table holds.
    [ModuleInitializer]
    internal static void RegisterWindowTranslations()
    {
        AddAll("{0} Previous game settings could not be fully restored.",
            tr: "{0} Oyundan önceki ayarların tamamı geri yüklenemedi.",
            zh: "{0} 未能完全恢复游戏前的设置。",
            hi: "{0} गेम से पहले की सभी सेटिंग वापस नहीं लाई जा सकीं।",
            es: "{0} No se pudieron restaurar por completo los ajustes anteriores al juego.",
            fr: "{0} Les réglages d’avant le jeu n’ont pas pu être entièrement rétablis.");
    }
}
