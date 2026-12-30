namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    internal const string StartupFromReplaceableFolderEn =
        "Run on Startup: Enabled. Other programs can change this folder; installing Nitro-Controller in Program Files is safer.";

    internal const string BootLightingNeedsProgramFilesEn =
        "The keyboard keeps its factory color until you sign in. To set your color earlier, move Nitro-Controller to Program Files.";
    internal const string BootLightingFailedEn =
        "The keyboard keeps its factory color until you sign in: the Windows task could not be created. The log says why.";

    /// <summary>Tells why the keyboard color is missing before sign-in; empty when there is nothing to tell.</summary>
    internal static string BootLightingNote(bool runsOnStartup, StartupTaskService.BootLighting state) => (runsOnStartup, state) switch
    {
        (true, StartupTaskService.BootLighting.FolderNotProtected) => BootLightingNeedsProgramFilesEn,
        (true, StartupTaskService.BootLighting.Failed) => BootLightingFailedEn,
        _ => string.Empty
    };

    private static void AddStartupSafety()
    {
        AddAll(BootLightingNeedsProgramFilesEn,
            tr: "Klavye, oturum açana kadar fabrika renginde kalır. Kendi renginin daha önce gelmesi için Nitro-Controller'ı Program Files'a taşı.",
            zh: "登录之前，键盘会保持出厂颜色。若要更早显示您的颜色，请将 Nitro-Controller 移到 Program Files。",
            hi: "साइन इन करने तक कीबोर्ड फ़ैक्टरी रंग में रहता है। अपना रंग पहले पाने के लिए Nitro-Controller को Program Files में ले जाएँ।",
            es: "El teclado mantiene el color de fábrica hasta que inicias sesión. Para ver antes tu color, mueve Nitro-Controller a Program Files.",
            fr: "Le clavier garde sa couleur d'usine jusqu'à l'ouverture de session. Pour avoir votre couleur plus tôt, déplacez Nitro-Controller dans Program Files.");
        AddAll(BootLightingFailedEn,
            tr: "Klavye, oturum açana kadar fabrika renginde kalır: Windows görevi oluşturulamadı. Nedeni günlükte yazıyor.",
            zh: "登录之前，键盘会保持出厂颜色：无法创建 Windows 任务。原因请查看日志。",
            hi: "साइन इन करने तक कीबोर्ड फ़ैक्टरी रंग में रहता है: Windows कार्य नहीं बनाया जा सका। कारण लॉग में है।",
            es: "El teclado mantiene el color de fábrica hasta que inicias sesión: no se pudo crear la tarea de Windows. El registro indica el motivo.",
            fr: "Le clavier garde sa couleur d'usine jusqu'à l'ouverture de session : la tâche Windows n'a pas pu être créée. Le journal indique pourquoi.");
        AddAll(StartupFromReplaceableFolderEn,
            tr: "Başlangıçta Çalıştır: Açık. Diğer programlar bu klasörü değiştirebilir; Nitro-Controller'ı Program Files'a kurmak daha güvenli.",
            zh: "开机启动：已启用。其他程序可以更改此文件夹；将 Nitro-Controller 安装到 Program Files 更安全。",
            hi: "स्टार्टअप पर चलाएँ: चालू। अन्य प्रोग्राम इस फ़ोल्डर को बदल सकते हैं; Nitro-Controller को Program Files में इंस्टॉल करना अधिक सुरक्षित है।",
            es: "Ejecutar al inicio: activado. Otros programas pueden modificar esta carpeta; es más seguro instalar Nitro-Controller en Program Files.",
            fr: "Lancer au démarrage : activé. D'autres programmes peuvent modifier ce dossier ; il est plus sûr d'installer Nitro-Controller dans Program Files.");
    }
}
