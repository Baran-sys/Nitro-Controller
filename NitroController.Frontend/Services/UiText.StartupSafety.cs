namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    internal const string StartupFromReplaceableFolderEn =
        "Run on Startup: Enabled. Other programs can change this folder; installing Nitro-Controller in Program Files is safer.";

    private static void AddStartupSafety()
    {
        AddAll(StartupFromReplaceableFolderEn,
            tr: "Başlangıçta Çalıştır: Açık. Diğer programlar bu klasörü değiştirebilir; Nitro-Controller'ı Program Files'a kurmak daha güvenli.",
            zh: "开机启动：已启用。其他程序可以更改此文件夹；将 Nitro-Controller 安装到 Program Files 更安全。",
            hi: "स्टार्टअप पर चलाएँ: चालू। अन्य प्रोग्राम इस फ़ोल्डर को बदल सकते हैं; Nitro-Controller को Program Files में इंस्टॉल करना अधिक सुरक्षित है।",
            es: "Ejecutar al inicio: activado. Otros programas pueden modificar esta carpeta; es más seguro instalar Nitro-Controller en Program Files.",
            fr: "Lancer au démarrage : activé. D'autres programmes peuvent modifier ce dossier ; il est plus sûr d'installer Nitro-Controller dans Program Files.");
        AddAll("Some Acer services could not be stopped.",
            tr: "Bazı Acer servisleri durdurulamadı.",
            zh: "部分 Acer 服务无法停止。",
            hi: "कुछ Acer सेवाएँ रोकी नहीं जा सकीं।",
            es: "No se pudieron detener algunos servicios de Acer.",
            fr: "Certains services Acer n'ont pas pu être arrêtés.");
        AddAll("Some Acer services could not be restored.",
            tr: "Bazı Acer servisleri geri açılamadı.",
            zh: "部分 Acer 服务无法恢复。",
            hi: "कुछ Acer सेवाएँ बहाल नहीं की जा सकीं।",
            es: "No se pudieron restaurar algunos servicios de Acer.",
            fr: "Certains services Acer n'ont pas pu être restaurés.");
    }
}
