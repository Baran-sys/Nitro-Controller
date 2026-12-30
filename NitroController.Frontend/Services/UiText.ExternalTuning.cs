namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    internal const string GpuClocksManagedEn = "{0} is running and manages GPU clocks. Nitro-Controller does not change them.";
    internal const string CpuLimitsManagedEn = "{0} is running and manages CPU limits and Turbo. Nitro-Controller does not change them, and Smart Boost does not lower Turbo.";
    internal const string GpuClocksScheduledEn = "{0} sets GPU clocks from a scheduled task, even while it is closed. Nitro-Controller does not change them.";
    internal const string BothToolsScheduledEn = "{0} also sets GPU clocks from a scheduled task. Both programs may change the same settings.";
    internal const string BothToolsManageEn = "{0} is running too. Both programs may change the same settings.";
    internal const string ToolSettingsNotAppliedEn = "Your settings here were not applied while {0} was managing them.";
    internal const string OpenToolEn = "Open {0}";
    internal const string LeaveToToolEn = "Leave it to {0}";
    internal const string ManageHereAnywayEn = "Manage here anyway";
    internal const string ApplyNowEn = "Apply now";
    internal const string CurrentGpuClocksEn = "Now: core {0} MHz, memory {1} MHz";
    internal const string CurrentGpuUndervoltEn = "Now: undervolt, at most {0} MHz at {1} mV (core {2} MHz, memory {3} MHz)";
    internal const string GpuClocksUnreadableEn = "Current GPU clocks could not be read. The GPU may be asleep.";
    internal const string CurrentCpuLimitsEn = "Now: PL1 {0} W, PL2 {1} W";
    internal const string CpuLimitsUnreadableEn = "Current CPU limits could not be read.";
    internal const string ToolNotOpenedEn = "{0} could not be opened. Open it from the taskbar.";
    internal const string AppliedExceptManagedEn = "Applied. Settings managed by the other program were left alone.";

    private static void AddExternalTuning()
    {
        AddAll(GpuClocksManagedEn,
            tr: "{0} açık ve GPU saat hızlarını o yönetiyor. Nitro-Controller bunları değiştirmez.",
            zh: "{0} 正在运行并管理 GPU 频率。Nitro-Controller 不会更改它们。",
            hi: "{0} चल रहा है और GPU क्लॉक संभाल रहा है। Nitro-Controller इन्हें नहीं बदलता।",
            es: "{0} está abierto y gestiona las frecuencias de la GPU. Nitro-Controller no las cambia.",
            fr: "{0} est ouvert et gère les fréquences du GPU. Nitro-Controller ne les modifie pas.");
        AddAll(CpuLimitsManagedEn,
            tr: "{0} açık; işlemci limitlerini ve Turbo'yu o yönetiyor. Nitro-Controller bunları değiştirmez, Smart Boost da Turbo'yu düşürmez.",
            zh: "{0} 正在运行并管理 CPU 限制和睿频。Nitro-Controller 不会更改它们，Smart Boost 也不会降低睿频。",
            hi: "{0} चल रहा है और CPU सीमाएँ व Turbo संभाल रहा है। Nitro-Controller इन्हें नहीं बदलता, और Smart Boost Turbo कम नहीं करता।",
            es: "{0} está abierto y gestiona los límites de la CPU y Turbo. Nitro-Controller no los cambia y Smart Boost no reduce Turbo.",
            fr: "{0} est ouvert et gère les limites du CPU et le Turbo. Nitro-Controller ne les modifie pas et Smart Boost ne réduit pas le Turbo.");
        AddAll(GpuClocksScheduledEn,
            tr: "{0}, kapalıyken bile GPU saatlerini zamanlanmış görevle ayarlıyor. Nitro-Controller bunları değiştirmez.",
            zh: "即使 {0} 已关闭，它也会通过计划任务设置 GPU 频率。Nitro-Controller 不会更改这些频率。",
            hi: "{0} बंद होने पर भी शेड्यूल किए गए कार्य से GPU क्लॉक सेट करता है। Nitro-Controller उन्हें नहीं बदलता।",
            es: "{0} ajusta las frecuencias de la GPU con una tarea programada, incluso cuando está cerrado. Nitro-Controller no las cambia.",
            fr: "{0} règle les fréquences du GPU via une tâche planifiée, même lorsqu'il est fermé. Nitro-Controller ne les modifie pas.");
        AddAll(BothToolsScheduledEn,
            tr: "{0} da GPU saatlerini zamanlanmış görevle ayarlıyor. İki program aynı ayarları değiştirebilir.",
            zh: "{0} 也会通过计划任务设置 GPU 频率。两个程序可能会更改相同的设置。",
            hi: "{0} भी शेड्यूल किए गए कार्य से GPU क्लॉक सेट करता है। दोनों प्रोग्राम एक ही सेटिंग बदल सकते हैं।",
            es: "{0} también ajusta las frecuencias de la GPU con una tarea programada. Ambos programas pueden cambiar los mismos ajustes.",
            fr: "{0} règle aussi les fréquences du GPU via une tâche planifiée. Les deux programmes peuvent modifier les mêmes réglages.");
        AddAll(BothToolsManageEn,
            tr: "{0} da açık. İki program aynı ayarları değiştirebilir.",
            zh: "{0} 也在运行。两个程序可能会更改相同的设置。",
            hi: "{0} भी चल रहा है। दोनों प्रोग्राम एक ही सेटिंग बदल सकते हैं।",
            es: "{0} también está abierto. Ambos programas pueden cambiar los mismos ajustes.",
            fr: "{0} est aussi ouvert. Les deux programmes peuvent modifier les mêmes réglages.");
        AddAll(ToolSettingsNotAppliedEn,
            tr: "{0} yönetirken buradaki ayarların uygulanmadı.",
            zh: "{0} 管理期间，此处的设置未被应用。",
            hi: "जब {0} इन्हें संभाल रहा था, तब यहाँ की आपकी सेटिंग लागू नहीं हुईं।",
            es: "Tus ajustes de aquí no se aplicaron mientras {0} los gestionaba.",
            fr: "Vos réglages ici n'ont pas été appliqués pendant que {0} les gérait.");
        AddAll(OpenToolEn, tr: "{0} programını aç", zh: "打开 {0}", hi: "{0} खोलें", es: "Abrir {0}", fr: "Ouvrir {0}");
        AddAll(LeaveToToolEn, tr: "{0} yönetsin", zh: "交给 {0} 管理", hi: "{0} को संभालने दें", es: "Dejarlo a {0}", fr: "Laisser {0} gérer");
        AddAll(ManageHereAnywayEn, tr: "Yine de buradan yönet", zh: "仍在此处管理", hi: "फिर भी यहीं से संभालें", es: "Gestionar aquí de todos modos", fr: "Gérer ici quand même");
        AddAll(ApplyNowEn, tr: "Şimdi uygula", zh: "立即应用", hi: "अभी लागू करें", es: "Aplicar ahora", fr: "Appliquer maintenant");
        AddAll("Saved settings applied.", tr: "Kayıtlı ayarlar uygulandı.", zh: "已应用保存的设置。", hi: "सहेजी गई सेटिंग लागू हुईं।",
            es: "Se aplicaron los ajustes guardados.", fr: "Réglages enregistrés appliqués.");
        AddAll(CurrentGpuClocksEn,
            tr: "Şu an: çekirdek {0} MHz, bellek {1} MHz",
            zh: "当前：核心 {0} MHz，显存 {1} MHz",
            hi: "अभी: कोर {0} MHz, मेमोरी {1} MHz",
            es: "Ahora: núcleo {0} MHz, memoria {1} MHz",
            fr: "Actuellement : cœur {0} MHz, mémoire {1} MHz");
        AddAll(CurrentGpuUndervoltEn,
            tr: "Şu an: undervolt, {1} mV'de en çok {0} MHz (çekirdek {2} MHz, bellek {3} MHz)",
            zh: "当前：降压，{1} mV 时最高 {0} MHz（核心 {2} MHz，显存 {3} MHz）",
            hi: "अभी: अंडरवोल्ट, {1} mV पर अधिकतम {0} MHz (कोर {2} MHz, मेमोरी {3} MHz)",
            es: "Ahora: undervolt, como máximo {0} MHz a {1} mV (núcleo {2} MHz, memoria {3} MHz)",
            fr: "Actuellement : undervolt, au plus {0} MHz à {1} mV (cœur {2} MHz, mémoire {3} MHz)");
        AddAll(GpuClocksUnreadableEn,
            tr: "Şu anki GPU saat hızları okunamadı. GPU uykuda olabilir.",
            zh: "无法读取当前 GPU 频率。GPU 可能处于休眠状态。",
            hi: "मौजूदा GPU क्लॉक पढ़े नहीं जा सके। GPU निष्क्रिय हो सकता है।",
            es: "No se pudieron leer las frecuencias actuales de la GPU. Puede estar en reposo.",
            fr: "Impossible de lire les fréquences actuelles du GPU. Il est peut-être en veille.");
        AddAll(CurrentCpuLimitsEn,
            tr: "Şu an: PL1 {0} W, PL2 {1} W", zh: "当前：PL1 {0} W，PL2 {1} W", hi: "अभी: PL1 {0} W, PL2 {1} W",
            es: "Ahora: PL1 {0} W, PL2 {1} W", fr: "Actuellement : PL1 {0} W, PL2 {1} W");
        AddAll(CpuLimitsUnreadableEn,
            tr: "Şu anki işlemci limitleri okunamadı.", zh: "无法读取当前 CPU 限制。", hi: "मौजूदा CPU सीमाएँ पढ़ी नहीं जा सकीं।",
            es: "No se pudieron leer los límites actuales de la CPU.", fr: "Impossible de lire les limites actuelles du CPU.");
        AddAll(ToolNotOpenedEn,
            tr: "{0} açılamadı. Görev çubuğundan aç.", zh: "无法打开 {0}。请从任务栏打开。", hi: "{0} नहीं खुल सका। इसे टास्कबार से खोलें।",
            es: "No se pudo abrir {0}. Ábrelo desde la barra de tareas.", fr: "Impossible d'ouvrir {0}. Ouvrez-le depuis la barre des tâches.");
        AddAll(AppliedExceptManagedEn,
            tr: "Uygulandı. Diğer programın yönettiği ayarlara dokunulmadı.",
            zh: "已应用。由其他程序管理的设置未作更改。",
            hi: "लागू हुआ। दूसरे प्रोग्राम द्वारा संभाली जा रही सेटिंग नहीं बदली गईं।",
            es: "Aplicado. Los ajustes que gestiona el otro programa no se tocaron.",
            fr: "Appliqué. Les réglages gérés par l'autre programme n'ont pas été modifiés.");
    }
}
