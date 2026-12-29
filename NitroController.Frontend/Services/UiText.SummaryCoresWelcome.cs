namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    internal const string HoursMinutesEn = "{0} h {1} min";
    internal const string MinutesEn = "{0} min";
    internal const string SummaryTemperaturesEn = "average {0}°C, highest {1}°C";
    internal const string SummaryPowerEn = "average {0} W";
    internal const string CoresWindowsEn = "Windows setting";
    internal const string CoresPreferEn = "Prefer E-cores";
    internal const string CoresOnlyEn = "Only E-cores";
    internal const string CoresFailedEn = "The core choice for battery could not be changed.";
    internal const string FeatureReadyEn = "Ready";
    internal const string FeatureUnsupportedEn = "Not on this laptop";
    internal const string FeatureUncertainEn = "Needs a check";
    internal const string FeaturePowerModesEn = "Power modes";
    internal const string FeatureModeKeyEn = "Mode key";
    internal const string FeatureFansEn = "Fan control";
    internal const string FeatureKeyboardEn = "Keyboard lighting";
    internal const string FeatureDisplayEn = "Display and GPU switching";
    internal const string FeatureBatteryEn = "Battery charge limit";
    internal const string WelcomeToolsEn = "Found: {0}. While it runs, Nitro-Controller leaves the clocks and limits it manages alone.";

    private static void AddSummaryCoresWelcome()
    {
        AddAll("Game Summary", tr: "Oyun Özeti", zh: "游戏总结", hi: "गेम सारांश", es: "Resumen del juego", fr: "Résumé du jeu");
        AddAll("Show play time, temperatures, and power after a game closes. Games under one minute and time asleep are not counted.",
            tr: "Oyun kapanınca süreyi, sıcaklıkları ve gücü göster. Bir dakikadan kısa oyunlar ve uykudaki süre sayılmaz.",
            zh: "游戏关闭后显示游戏时长、温度和功耗。不足一分钟的游戏和睡眠时间不计入。",
            hi: "गेम बंद होने पर खेलने का समय, तापमान और पावर दिखाएँ। एक मिनट से कम के गेम और स्लीप का समय नहीं गिना जाता।",
            es: "Muestra el tiempo de juego, las temperaturas y el consumo al cerrar un juego. No cuentan las partidas de menos de un minuto ni el tiempo en suspensión.",
            fr: "Affiche la durée, les températures et la puissance à la fermeture d'un jeu. Les parties de moins d'une minute et la mise en veille ne comptent pas.");
        AddAll(HoursMinutesEn, tr: "{0} sa {1} dk", zh: "{0} 小时 {1} 分钟", hi: "{0} घं {1} मि", es: "{0} h {1} min", fr: "{0} h {1} min");
        AddAll(MinutesEn, tr: "{0} dk", zh: "{0} 分钟", hi: "{0} मि", es: "{0} min", fr: "{0} min");
        AddAll(SummaryTemperaturesEn, tr: "ortalama {0}°C, en yüksek {1}°C", zh: "平均 {0}°C，最高 {1}°C", hi: "औसत {0}°C, अधिकतम {1}°C",
            es: "media {0}°C, máxima {1}°C", fr: "moyenne {0}°C, maximum {1}°C");
        AddAll(SummaryPowerEn, tr: "ortalama {0} W", zh: "平均 {0} W", hi: "औसत {0} W", es: "media {0} W", fr: "moyenne {0} W");

        AddAll("Cores on Battery", tr: "Pilde Çekirdekler", zh: "电池供电时的核心", hi: "बैटरी पर कोर", es: "Núcleos con batería", fr: "Cœurs sur batterie");
        AddAll("Which CPU cores Windows uses on battery. E-cores use less power but are slower. Only for CPUs with P-cores and E-cores; the earlier Windows setting returns when the app closes.",
            tr: "Windows'un pilde kullanacağı işlemci çekirdekleri. E çekirdekleri daha az güç harcar ama daha yavaştır. Yalnızca P ve E çekirdekli işlemcilerde; program kapanınca eski Windows ayarı geri gelir.",
            zh: "电池供电时 Windows 使用的 CPU 核心。E 核更省电但更慢。仅适用于同时具有 P 核和 E 核的 CPU；应用关闭后恢复原来的 Windows 设置。",
            hi: "बैटरी पर Windows कौन से CPU कोर उपयोग करे। E-कोर कम पावर लेते हैं पर धीमे हैं। केवल P-कोर और E-कोर वाले CPU के लिए; ऐप बंद होने पर पहले की Windows सेटिंग लौट आती है।",
            es: "Núcleos de la CPU que usa Windows con batería. Los núcleos E consumen menos, pero son más lentos. Solo para CPU con núcleos P y E; al cerrar la aplicación vuelve el ajuste anterior de Windows.",
            fr: "Cœurs du CPU utilisés par Windows sur batterie. Les cœurs E consomment moins mais sont plus lents. Uniquement pour les CPU à cœurs P et E ; le réglage Windows précédent revient à la fermeture de l'application.");
        AddAll(CoresWindowsEn, tr: "Windows ayarı", zh: "Windows 设置", hi: "Windows सेटिंग", es: "Ajuste de Windows", fr: "Réglage Windows");
        AddAll(CoresPreferEn, tr: "E çekirdeklerini tercih et", zh: "优先使用 E 核", hi: "E-कोर को प्राथमिकता", es: "Preferir núcleos E", fr: "Préférer les cœurs E");
        AddAll(CoresOnlyEn, tr: "Yalnızca E çekirdekleri", zh: "仅使用 E 核", hi: "केवल E-कोर", es: "Solo núcleos E", fr: "Cœurs E uniquement");
        AddAll(CoresFailedEn, tr: "Pildeki çekirdek seçimi değiştirilemedi.", zh: "无法更改电池供电时的核心选择。", hi: "बैटरी के लिए कोर विकल्प नहीं बदला जा सका।",
            es: "No se pudo cambiar la elección de núcleos con batería.", fr: "Impossible de modifier le choix des cœurs sur batterie.");

        AddAll("Welcome", tr: "Hoş Geldin", zh: "欢迎", hi: "स्वागत है", es: "Te damos la bienvenida", fr: "Bienvenue");
        AddAll("Get Started", tr: "Başla", zh: "开始使用", hi: "शुरू करें", es: "Empezar", fr: "Commencer");
        AddAll(FeatureReadyEn, tr: "Hazır", zh: "就绪", hi: "तैयार", es: "Listo", fr: "Prêt");
        AddAll(FeatureUnsupportedEn, tr: "Bu laptopta yok", zh: "此笔记本不支持", hi: "इस लैपटॉप में नहीं", es: "No está en este portátil", fr: "Absent de ce portable");
        AddAll(FeatureUncertainEn, tr: "Kontrol edilmeli", zh: "需要检查", hi: "जाँच ज़रूरी", es: "Hay que revisarlo", fr: "À vérifier");
        AddAll(FeaturePowerModesEn, tr: "Güç modları", zh: "电源模式", hi: "पावर मोड", es: "Modos de energía", fr: "Modes d'alimentation");
        AddAll(FeatureModeKeyEn, tr: "Mod tuşu", zh: "模式键", hi: "मोड कुंजी", es: "Tecla de modo", fr: "Touche de mode");
        AddAll(FeatureFansEn, tr: "Fan kontrolü", zh: "风扇控制", hi: "पंखा नियंत्रण", es: "Control de ventiladores", fr: "Contrôle des ventilateurs");
        AddAll(FeatureKeyboardEn, tr: "Klavye ışığı", zh: "键盘灯光", hi: "कीबोर्ड लाइटिंग", es: "Iluminación del teclado", fr: "Éclairage du clavier");
        AddAll(FeatureDisplayEn, tr: "Ekran ve GPU geçişi", zh: "显示和 GPU 切换", hi: "डिस्प्ले और GPU स्विचिंग", es: "Pantalla y cambio de GPU", fr: "Écran et changement de GPU");
        AddAll(FeatureBatteryEn, tr: "Pil şarj sınırı", zh: "电池充电上限", hi: "बैटरी चार्ज सीमा", es: "Límite de carga de la batería", fr: "Limite de charge de la batterie");
        AddAll(WelcomeToolsEn,
            tr: "Bulundu: {0}. O çalışırken Nitro-Controller onun yönettiği saat hızlarına ve limitlere dokunmaz.",
            zh: "已发现：{0}。它运行时，Nitro-Controller 不会更改由它管理的频率和限制。",
            hi: "मिला: {0}। उसके चलते समय Nitro-Controller उसके द्वारा संभाली जा रही क्लॉक और सीमाएँ नहीं बदलता।",
            es: "Encontrado: {0}. Mientras está abierto, Nitro-Controller no toca las frecuencias ni los límites que gestiona.",
            fr: "Trouvé : {0}. Pendant son exécution, Nitro-Controller ne touche pas aux fréquences ni aux limites qu'il gère.");
    }
}
