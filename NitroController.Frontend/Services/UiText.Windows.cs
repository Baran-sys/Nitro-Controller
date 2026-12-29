using System.Runtime.CompilerServices;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    // Window messages that no other table holds.
    [ModuleInitializer]
    internal static void RegisterWindowTranslations()
    {
        AddAll("Open Near Tray",
            tr: "Tepsinin Yanında Aç",
            zh: "在托盘旁打开",
            hi: "ट्रे के पास खोलें",
            es: "Abrir junto a la bandeja",
            fr: "Ouvrir près de la zone de notification");
        AddAll("Open the main window next to the system tray instead of in the middle of the screen.",
            tr: "Ana pencereyi ekranın ortasında değil, sistem tepsisinin yanında açar.",
            zh: "在系统托盘旁打开主窗口，而不是在屏幕中央。",
            hi: "मुख्य विंडो को स्क्रीन के बीच के बजाय सिस्टम ट्रे के पास खोलता है।",
            es: "Abre la ventana principal junto a la bandeja del sistema en lugar de en el centro de la pantalla.",
            fr: "Ouvre la fenêtre principale près de la zone de notification plutôt qu’au centre de l’écran.");
        AddAll("{0} Previous game settings could not be fully restored.",
            tr: "{0} Oyundan önceki ayarların tamamı geri yüklenemedi.",
            zh: "{0} 未能完全恢复游戏前的设置。",
            hi: "{0} गेम से पहले की सभी सेटिंग वापस नहीं लाई जा सकीं।",
            es: "{0} No se pudieron restaurar por completo los ajustes anteriores al juego.",
            fr: "{0} Les réglages d’avant le jeu n’ont pas pu être entièrement rétablis.");
    }
}
