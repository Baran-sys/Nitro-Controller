using System.Runtime.CompilerServices;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    // Names of controls that show only an icon; a screen reader reads them out.
    [ModuleInitializer]
    internal static void RegisterWindowNameTranslations()
    {
        AddAll("Keep Window Open", tr: "Pencereyi Açık Tut", zh: "保持窗口打开", hi: "विंडो खुली रखें", es: "Mantener la ventana abierta", fr: "Garder la fenêtre ouverte");
        AddAll("Dismiss", tr: "Kapat", zh: "关闭", hi: "हटाएँ", es: "Descartar", fr: "Ignorer");
        AddAll("Refresh Rate", tr: "Yenileme Hızı", zh: "刷新率", hi: "रिफ़्रेश रेट", es: "Frecuencia de actualización", fr: "Fréquence de rafraîchissement");
        AddAll("Close Process", tr: "Süreci Kapat", zh: "关闭进程", hi: "प्रोसेस बंद करें", es: "Cerrar proceso", fr: "Fermer le processus");
        AddAll("Don't Save", tr: "Kaydetme", zh: "不保存", hi: "सहेजें नहीं", es: "No guardar", fr: "Ne pas enregistrer");
        AddAll("Your game settings have changes that are not saved. Save them?", tr: "Oyun ayarlarında kaydedilmemiş değişiklikler var. Kaydedilsin mi?", zh: "游戏设置有未保存的更改。要保存吗？", hi: "गेम सेटिंग्स में बिना सहेजे बदलाव हैं। क्या उन्हें सहेजें?", es: "Hay cambios sin guardar en los ajustes de los juegos. ¿Quieres guardarlos?", fr: "Les réglages des jeux ont des modifications non enregistrées. Les enregistrer ?");
    }
}
