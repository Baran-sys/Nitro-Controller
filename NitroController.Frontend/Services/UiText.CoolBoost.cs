using System.Runtime.CompilerServices;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    [ModuleInitializer]
    internal static void RegisterCoolBoostTranslations()
    {
        // A product name of Acer's, the same everywhere.
        AddAll("CoolBoost", tr: "CoolBoost", zh: "CoolBoost", hi: "CoolBoost", es: "CoolBoost", fr: "CoolBoost");
        AddAll("Acer's own setting: lets the fans spin faster in Auto. It has no effect in Max and Custom.",
            tr: "Acer'ın kendi ayarı: Otomatik modda fanların daha hızlı dönmesini sağlar. Maksimum ve Özel modda etkisi yoktur.",
            zh: "Acer 自带设置：让风扇在自动模式下转得更快。在最大和自定义模式下无效。",
            hi: "Acer की अपनी सेटिंग: स्वतः मोड में पंखों को और तेज़ घूमने देता है। अधिकतम और कस्टम में इसका असर नहीं होता।",
            es: "Ajuste propio de Acer: permite que los ventiladores giren más rápido en Automático. No tiene efecto en Máximo ni en Personalizado.",
            fr: "Réglage propre à Acer : permet aux ventilateurs de tourner plus vite en Auto. Sans effet en Max et en Personnalisé.");
        AddAll("Acer lists CoolBoost for this model, but nobody has confirmed it with this app yet.",
            tr: "Acer bu modelde CoolBoost olduğunu yazıyor, ama bu uygulamayla henüz kimse doğrulamadı.",
            zh: "Acer 标明此型号支持 CoolBoost，但尚未有人在本应用中确认。",
            hi: "Acer के अनुसार इस मॉडल में CoolBoost है, लेकिन इस ऐप के साथ अभी तक किसी ने इसकी पुष्टि नहीं की है।",
            es: "Acer indica que este modelo tiene CoolBoost, pero nadie lo ha confirmado todavía con esta aplicación.",
            fr: "Acer indique CoolBoost pour ce modèle, mais personne ne l’a encore confirmé avec cette application.");
        AddAll("The laptop did not answer. Open this window again to retry.",
            tr: "Laptop yanıt vermedi. Yeniden denemek için bu pencereyi tekrar aç.",
            zh: "笔记本没有响应。重新打开此窗口以重试。",
            hi: "लैपटॉप ने जवाब नहीं दिया। दोबारा कोशिश के लिए यह विंडो फिर से खोलें।",
            es: "El portátil no respondió. Vuelve a abrir esta ventana para reintentarlo.",
            fr: "L’ordinateur n’a pas répondu. Rouvrez cette fenêtre pour réessayer.");
        AddAll("Could not change CoolBoost.",
            tr: "CoolBoost değiştirilemedi.",
            zh: "无法更改 CoolBoost。",
            hi: "CoolBoost बदला नहीं जा सका।",
            es: "No se pudo cambiar CoolBoost.",
            fr: "Impossible de modifier CoolBoost.");
    }
}
