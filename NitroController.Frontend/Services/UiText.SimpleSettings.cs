using System.Runtime.CompilerServices;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    [ModuleInitializer]
    internal static void RegisterSimpleSettingsTranslations()
    {
        AddAll("Search settings",
            tr: "Ayarlarda ara",
            zh: "搜索设置",
            hi: "सेटिंग्स खोजें",
            es: "Buscar ajustes",
            fr: "Rechercher un réglage");
        AddAll("Show Advanced Settings",
            tr: "Gelişmiş Ayarları Göster",
            zh: "显示高级设置",
            hi: "उन्नत सेटिंग्स दिखाएँ",
            es: "Mostrar ajustes avanzados",
            fr: "Afficher les réglages avancés");
        AddAll("Also list tuning, diagnostics, and other special settings, in every window. Hidden settings keep working.",
            tr: "İnce ayar, tanılama ve diğer özel ayarları bütün pencerelerde listeler. Gizli ayarlar çalışmaya devam eder.",
            zh: "在所有窗口中同时列出调校、诊断和其他特殊设置。隐藏的设置仍然有效。",
            hi: "सभी विंडो में ट्यूनिंग, निदान और अन्य विशेष सेटिंग्स भी दिखाता है। छिपी सेटिंग्स काम करती रहती हैं।",
            es: "Muestra también, en todas las ventanas, los ajustes de rendimiento, diagnóstico y otros especiales. Los ajustes ocultos siguen funcionando.",
            fr: "Affiche aussi, dans toutes les fenêtres, les réglages de performance, de diagnostic et autres réglages particuliers. Les réglages masqués restent actifs.");
        AddAll("Some settings are hidden.",
            tr: "Bazı ayarlar gizli.",
            zh: "部分设置已隐藏。",
            hi: "कुछ सेटिंग्स छिपी हैं।",
            es: "Algunos ajustes están ocultos.",
            fr: "Certains réglages sont masqués.");
        AddAll("No settings found.",
            tr: "Ayar bulunamadı.",
            zh: "未找到设置。",
            hi: "कोई सेटिंग नहीं मिली।",
            es: "No se encontraron ajustes.",
            fr: "Aucun réglage trouvé.");
        AddAll("Ready-Made Curves",
            tr: "Hazır Eğriler",
            zh: "预设曲线",
            hi: "तैयार कर्व",
            es: "Curvas predefinidas",
            fr: "Courbes prêtes à l’emploi");
        AddAll("Cool",
            tr: "Serin",
            zh: "强冷",
            hi: "ठंडा",
            es: "Fresco",
            fr: "Frais");
        AddAll("Slow fans for everyday work; full speed only when hot. Nothing changes until you press Apply.",
            tr: "Günlük iş için yavaş fanlar; yalnızca ısınınca tam hız. Uygula'ya basana kadar bir şey değişmez.",
            zh: "日常使用时风扇低速运转，仅在高温时全速。点击“应用”前不会更改。",
            hi: "रोज़ के काम के लिए धीमे फ़ैन; केवल गर्म होने पर पूरी गति। लागू करें दबाने तक कुछ नहीं बदलता।",
            es: "Ventiladores lentos para el uso diario; velocidad máxima solo con calor. Nada cambia hasta que pulses Aplicar.",
            fr: "Ventilateurs lents au quotidien ; pleine vitesse seulement à chaud. Rien ne change avant d’appuyer sur Appliquer.");
        AddAll("A middle ground between noise and cooling. Nothing changes until you press Apply.",
            tr: "Ses ile soğutma arasında denge. Uygula'ya basana kadar bir şey değişmez.",
            zh: "在噪音与散热之间取得平衡。点击“应用”前不会更改。",
            hi: "शोर और कूलिंग के बीच संतुलन। लागू करें दबाने तक कुछ नहीं बदलता।",
            es: "Equilibrio entre ruido y refrigeración. Nada cambia hasta que pulses Aplicar.",
            fr: "Un compromis entre bruit et refroidissement. Rien ne change avant d’appuyer sur Appliquer.");
        AddAll("Fans speed up early for the lowest temperatures, with more noise. Nothing changes until you press Apply.",
            tr: "En düşük sıcaklık için fanlar erken hızlanır, ses artar. Uygula'ya basana kadar bir şey değişmez.",
            zh: "风扇提前加速以获得最低温度，噪音更大。点击“应用”前不会更改。",
            hi: "सबसे कम तापमान के लिए फ़ैन जल्दी तेज़ होते हैं, शोर बढ़ता है। लागू करें दबाने तक कुछ नहीं बदलता।",
            es: "Los ventiladores aceleran antes para bajar la temperatura, con más ruido. Nada cambia hasta que pulses Aplicar.",
            fr: "Les ventilateurs accélèrent tôt pour des températures plus basses, avec plus de bruit. Rien ne change avant d’appuyer sur Appliquer.");
        AddAll("Speed Changes",
            tr: "Hız Değişimi",
            zh: "转速变化",
            hi: "गति परिवर्तन",
            es: "Cambios de velocidad",
            fr: "Variations de vitesse");
        AddAll("How quickly fans speed up and slow down",
            tr: "Fanlar ne kadar çabuk hızlanıp yavaşlar",
            zh: "风扇加速和减速的快慢",
            hi: "फ़ैन कितनी जल्दी तेज़ और धीमे होते हैं",
            es: "Con qué rapidez aceleran y frenan los ventiladores",
            fr: "Rapidité d’accélération et de ralentissement des ventilateurs");
        AddAll("Idle & Noise",
            tr: "Boşta Çalışma ve Ses",
            zh: "待机与噪音",
            hi: "निष्क्रियता और शोर",
            es: "Reposo y ruido",
            fr: "Repos et bruit");
        AddAll("What fans do when the laptop is cool",
            tr: "Laptop serinken fanlar ne yapar",
            zh: "笔记本较凉时风扇的行为",
            hi: "लैपटॉप ठंडा होने पर फ़ैन क्या करते हैं",
            es: "Qué hacen los ventiladores con el portátil frío",
            fr: "Comportement des ventilateurs quand le portable est froid");
        AddAll("Safety & Sensors",
            tr: "Güvenlik ve Sensörler",
            zh: "安全与传感器",
            hi: "सुरक्षा और सेंसर",
            es: "Seguridad y sensores",
            fr: "Sécurité et capteurs");
        AddAll("Temperature limits, direct control",
            tr: "Sıcaklık sınırları, doğrudan kontrol",
            zh: "温度上限、直接控制",
            hi: "तापमान सीमाएँ, सीधा नियंत्रण",
            es: "Límites de temperatura, control directo",
            fr: "Limites de température, contrôle direct");
        AddAll("Applied, but the laptop keeps its own CPU limit for each mode. The lower one counts.",
            tr: "Uygulandı, ama laptop her mod için kendi CPU sınırını korur. Düşük olan geçerlidir.",
            zh: "已应用，但笔记本在每个模式下仍保留自己的 CPU 限制，以较低者为准。",
            hi: "लागू हो गया, लेकिन लैपटॉप हर मोड के लिए अपनी CPU सीमा रखता है। जो सीमा कम है वही लागू होती है।",
            es: "Aplicado, pero el portátil mantiene su propio límite de CPU en cada modo. Cuenta el más bajo.",
            fr: "Appliqué, mais le portable garde sa propre limite CPU pour chaque mode. La plus basse s'applique.");
        AddAll("Too Warm for 0 RPM",
            tr: "0 RPM için fazla sıcak",
            zh: "温度过高，无法停转",
            hi: "0 RPM के लिए बहुत गर्म",
            es: "Demasiado caliente para 0 RPM",
            fr: "Trop chaud pour 0 tr/min");
        AddAll("Calibration",
            tr: "Kalibrasyon",
            zh: "校准",
            hi: "कैलिब्रेशन",
            es: "Calibración",
            fr: "Étalonnage");
    }
}
