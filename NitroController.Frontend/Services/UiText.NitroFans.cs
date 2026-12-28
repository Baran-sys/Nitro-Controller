using System.Collections.Generic;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    private static void AddNitroFanControls()
    {
        AddNitroFanEntries(
            Chinese,
            curveTip: "实线 = 自定义曲线；虚线 = 原厂 EC 参考曲线。拖动节点调整；双击添加，右键删除。",
            zeroFanStop: "0 RPM -> 停转 (0 RPM)",
            zeroCapable: "支持 0 RPM",
            directEcSmoothTitle: "直连 EC 平滑风扇控制",
            directEcStepsTitle: "直连 EC {0} 级风扇控制",
            directEcTip: "在已验证的 Compal EC 笔记本上绕过 WMI 10% 粗档与 3000 RPM 跳变区，使用平滑多级 PWM 控制并带自动高温/退出安全恢复。",
            directEcZeroStopFmt: "0 RPM -> 直连 EC 停转 (0/{0})",
            directEcActiveFmt: "直连 EC {0} 级已启用",
            calibrateAutoTip: "自动验证本机最佳风扇控制方案（Compal 直连 EC PWM 或 WMI）并校准真实转速响应，无需额外操作。",
            directEcTestBtn: "直连 EC 测试",
            directEcTestTip: "运行约 11 秒温和直连 EC 安全验证（低速 -> 0 RPM -> 自动恢复；绝不拉满转速）。",
            acousticBalanceTitle: "声学风扇平衡（交叉散热）",
            acousticBalanceTip: "非对称提升较慢风扇转速以辅助共享热管散热，并柔和降低峰值风扇转速以减少噪音，保持 200 RPM 防拍频差并在高温时解除降速（CPU ≥ 88°C / GPU ≥ 82°C）。",
            idleBehaviorTitle: "待机风扇行为",
            idleBehaviorTip: "选择曲线目标为 0 RPM 时风扇的行为：真正的 0 RPM 停转（支持时）、静音 EC 自动或最低手动转速。每个风扇都有自己的曲线，因此可以只停 GPU 风扇。",
            idleOptZero: "0 RPM（停转）",
            idleOptAuto: "静音 EC 自动",
            idleOptMinManual: "最低手动转速",
            advDiagHeader: "高级与诊断");

        AddNitroFanEntries(
            Hindi,
            curveTip: "ठोस रेखा = आपका कस्टम कर्व; डैश रेखा = फ़ैक्टरी EC संदर्भ। बिंदु खींचें; जोड़ने के लिए डबल-क्लिक, हटाने के लिए राइट-क्लिक करें।",
            zeroFanStop: "0 RPM -> पंखा बंद (0 RPM)",
            zeroCapable: "0 RPM समर्थित",
            directEcSmoothTitle: "डायरेक्ट EC स्मूथ फैन नियंत्रण",
            directEcStepsTitle: "डायरेक्ट EC {0}-स्टेप फैन नियंत्रण",
            directEcTip: "सत्यापित Compal EC लैपटॉप पर मोटे WMI 10% गियर और 3000 RPM किक-ज़ोन को बायपास कर सुगम PWM नियंत्रण व स्वचालित थर्मल/एग्ज़िट सुरक्षा बहाली।",
            directEcZeroStopFmt: "0 RPM -> डायरेक्ट-EC पंखा बंद (0/{0})",
            directEcActiveFmt: "डायरेक्ट-EC {0}-स्टेप सक्रिय",
            calibrateAutoTip: "अपने लैपटॉप का सर्वोत्तम समर्थित फैन नियंत्रण (Compal Direct-EC PWM या WMI) स्वतः सत्यापित व कैलिब्रेट करें — किसी अतिरिक्त चरण की आवश्यकता नहीं।",
            directEcTestBtn: "डायरेक्ट-EC परीक्षण",
            directEcTestTip: "सौम्य 11-सेकंड डायरेक्ट-EC सत्यापन चलाएँ (लो स्पीड -> 0 RPM -> ऑटो बहाली; कभी मैक्स नहीं चलाता)।",
            acousticBalanceTitle: "ध्वनिक फैन संतुलन (क्रॉस-कूलिंग)",
            acousticBalanceTip: "साझा हीटपाइप पर कूलिंग में सहायता हेतु धीमे पंखे को बढ़ाता है और कम शोर हेतु शीर्ष RPM को हल्का कम करता है; 200 RPM अंतर व उच्च तापमान सुरक्षा (CPU ≥ 88°C / GPU ≥ 82°C) बनाए रखता है।",
            idleBehaviorTitle: "आइडल फैन व्यवहार",
            idleBehaviorTip: "कर्व 0 RPM लक्षित होने पर पंखे का व्यवहार चुनें: वास्तविक 0 RPM स्टॉप (समर्थित होने पर), साइलेंट EC ऑटो, या न्यूनतम मैनुअल RPM। हर पंखे का अपना कर्व है, इसलिए केवल GPU पंखा भी रुक सकता है।",
            idleOptZero: "0 RPM (फैन बंद)",
            idleOptAuto: "साइलेंट EC ऑटो",
            idleOptMinManual: "न्यूनतम मैनुअल RPM",
            advDiagHeader: "उन्नत और निदान");

        AddNitroFanEntries(
            Spanish,
            curveTip: "Línea sólida = tu curva personalizada; línea discontinua = referencia EC de fábrica. Arrastra puntos; doble clic añade, clic derecho elimina.",
            zeroFanStop: "0 RPM -> Parada de ventilador (0 RPM)",
            zeroCapable: "Compatible con 0 RPM",
            directEcSmoothTitle: "Control directo EC fluido",
            directEcStepsTitle: "Control directo EC de {0} pasos",
            directEcTip: "Evita los saltos WMI del 10% y la zona de 3000 RPM en portátiles Compal EC verificados con PWM fluido y restauración automática por temperatura/salida.",
            directEcZeroStopFmt: "0 RPM -> Parada Direct-EC (0/{0})",
            directEcActiveFmt: "Direct-EC {0} pasos activo",
            calibrateAutoTip: "Verifica y calibra automáticamente el mejor control de ventiladores compatible (Compal Direct-EC PWM o WMI) sin pasos adicionales.",
            directEcTestBtn: "Prueba Direct-EC",
            directEcTestTip: "Ejecuta una verificación suave de 11 s Direct-EC (velocidad baja -> 0 RPM -> restaurar Auto; nunca pone velocidad máxima).",
            acousticBalanceTitle: "Equilibrio acústico de ventiladores",
            acousticBalanceTip: "Eleva asimétricamente el ventilador más lento para ayudar en los heatpipes compartidos y reduce suavemente el pico de RPM manteniendo un desfase de 200 RPM y protección térmica (CPU ≥ 88°C / GPU ≥ 82°C).",
            idleBehaviorTitle: "Comportamiento en reposo",
            idleBehaviorTip: "Elige qué hacen los ventiladores cuando la curva apunta a 0 RPM: parada real a 0 RPM (si es compatible), EC Auto silencioso o RPM manual mínimo. Cada ventilador sigue su propia curva, así que puede pararse solo el de la GPU.",
            idleOptZero: "0 RPM (Parada)",
            idleOptAuto: "EC Auto silencioso",
            idleOptMinManual: "RPM manual mínimo",
            advDiagHeader: "Avanzado y Diagnóstico");

        AddNitroFanEntries(
            French,
            curveTip: "Ligne pleine = votre courbe personnalisée ; pointillés = référence EC d'usine. Glissez les points ; double-clic pour ajouter, clic droit pour supprimer.",
            zeroFanStop: "0 tr/min -> Arrêt ventilateur (0 tr/min)",
            zeroCapable: "Compatible 0 tr/min",
            directEcSmoothTitle: "Contrôle Direct EC fluide",
            directEcStepsTitle: "Contrôle Direct EC {0} paliers",
            directEcTip: "Contourne les paliers WMI 10% et le saut à 3000 tr/min sur les PC Compal EC vérifiés avec PWM fluide et restauration auto thermique/fermeture.",
            directEcZeroStopFmt: "0 tr/min -> Arrêt Direct-EC (0/{0})",
            directEcActiveFmt: "Direct-EC {0} paliers actif",
            calibrateAutoTip: "Vérifie et calibre automatiquement le meilleur contrôle de ventilateur pris en charge (Compal Direct-EC PWM ou WMI) sans étape supplémentaire.",
            directEcTestBtn: "Test Direct-EC",
            directEcTestTip: "Lance une vérification douce de 11 s Direct-EC (basse vitesse -> 0 tr/min -> retour Auto ; ne commande jamais Max).",
            acousticBalanceTitle: "Équilibrage acoustique des ventilateurs",
            acousticBalanceTip: "Augmente asymétriquement le ventilateur le plus lent pour aider les caloducs partagés et réduit légèrement le pic RPM avec un décalage de 200 RPM et une sécurité thermique (CPU ≥ 88°C / GPU ≥ 82°C).",
            idleBehaviorTitle: "Comportement au repos",
            idleBehaviorTip: "Choisissez le comportement des ventilateurs à 0 tr/min : arrêt réel à 0 tr/min (si pris en charge), EC Auto silencieux ou tr/min manuel minimal. Chaque ventilateur suit sa propre courbe : celui du GPU peut donc s'arrêter seul.",
            idleOptZero: "0 tr/min (Arrêt)",
            idleOptAuto: "EC Auto silencieux",
            idleOptMinManual: "Tr/min manuel minimal",
            advDiagHeader: "Avancé et Diagnostic");

        AddNitroFanEntries(
            Turkish,
            curveTip: "Düz çizgi = özel eğriniz; kesikli çizgi = fabrika EC referansı. Noktaları sürükleyin; çift tıkla ekleyin, sağ tıkla silin.",
            zeroFanStop: "0 RPM -> Fan Durdurma (0 RPM)",
            zeroCapable: "0 RPM Destekli",
            directEcSmoothTitle: "Direct EC Pürüzsüz Fan Kontrolü",
            directEcStepsTitle: "Direct EC {0} Kademeli Fan Kontrolü",
            directEcTip: "Doğrulanmış Compal EC cihazlarda kaba WMI %10 kademelerini ve 3000 RPM sıçramasını atlayıp pürüzsüz çok kademeli PWM ve otomatik ısı/çıkış koruması sağlar.",
            directEcZeroStopFmt: "0 RPM -> Direct-EC Fan Durdurma (0/{0})",
            directEcActiveFmt: "Direct-EC {0} Kademe Aktif",
            calibrateAutoTip: "Cihazınızın desteklediği en iyi fan kontrolünü (Compal Direct-EC PWM veya WMI) ek kurulum gerektirmeden doğrular ve gerçek RPM - fan gücü tepkisini kalibre eder.",
            directEcTestBtn: "Direct-EC Test",
            directEcTestTip: "11 saniyelik hafif bir Direct-EC doğrulaması çalıştırır (düşük hız -> 0 RPM -> Auto dönüş; asla maksimum hıza çıkmaz).",
            acousticBalanceTitle: "Akustik Fan Dengeleme (Çapraz Soğutma)",
            acousticBalanceTip: "Ortak ısı borularında soğutmaya destek olmak için yavaş fanı hızlandırır ve daha sessiz çalışma için tepe devrini hafifçe düşürür. Uğultuyu önlemek için fanlar arasında 200 RPM fark bırakır; yüksek sıcaklıkta (CPU ≥ 88°C / GPU ≥ 82°C) devir düşürmeyi bırakır.",
            idleBehaviorTitle: "Boşta Fan Davranışı",
            idleBehaviorTip: "Eğri 0 RPM hedeflediğinde fanların ne yapacağını seçin: gerçek 0 RPM durdurma (destekleniyorsa), sessiz EC Auto veya minimum manuel devir. Her fanın kendi eğrisi vardır, yani yalnız GPU fanı da durabilir.",
            idleOptZero: "0 RPM (Fan Durdur)",
            idleOptAuto: "Sessiz EC Auto",
            idleOptMinManual: "Min. Manuel Devir",
            advDiagHeader: "Gelişmiş ve Tanılama");

        Turkish["Mode Button Action"] = "Mod Tuşu Eylemi";
        Turkish["Cycle Modes"] = "Modları Değiştir";
        Turkish["Toggle Turbo"] = "Turbo Aç / Kapat";
        Turkish["Step Down EC Mode at Idle"] = "Boşta EC Modunu Düşür";
        Turkish["In Performance or Turbo mode, temporarily steps the EC down to Quiet/Balanced while idle so fans stay quiet (the chassis Mode LED may change color) and automatically restores Turbo/Performance under load. Turn off to keep the native EC mode and LED unchanged."] = "Performans veya Turbo modunda boşta fanların sessiz kalması için EC'yi geçici olarak Sessiz/Dengeli moduna çeker (kasa Mod LED rengi değişebilir) ve yük altında otomatik olarak Turbo/Performans moduna geri döner. Yerel EC modunu ve LED rengini sabit tutmak için kapatın.";

        Chinese["Mode Button Action"] = "模式键操作";
        Chinese["Cycle Modes"] = "循环切换模式";
        Chinese["Toggle Turbo"] = "开关极速模式";
        Chinese["Step Down EC Mode at Idle"] = "待机时降低 EC 模式";
        Chinese["In Performance or Turbo mode, temporarily steps the EC down to Quiet/Balanced while idle so fans stay quiet (the chassis Mode LED may change color) and automatically restores Turbo/Performance under load. Turn off to keep the native EC mode and LED unchanged."] = "在性能或极速模式下，待机时临时将 EC 降至安静/均衡以保持风扇安静（机身模式灯颜色可能变化），负载时自动恢复极速/性能模式。关闭以保持原生 EC 模式与指示灯不变。";

        Hindi["Mode Button Action"] = "मोड बटन क्रिया";
        Hindi["Cycle Modes"] = "मोड क्रम से बदलें";
        Hindi["Toggle Turbo"] = "टर्बो चालू / बंद";
        Hindi["Step Down EC Mode at Idle"] = "आइडल में EC मोड कम करें";
        Hindi["In Performance or Turbo mode, temporarily steps the EC down to Quiet/Balanced while idle so fans stay quiet (the chassis Mode LED may change color) and automatically restores Turbo/Performance under load. Turn off to keep the native EC mode and LED unchanged."] = "परफॉर्मेंस या टर्बो मोड में आइडल के दौरान पंखे शांत रखने के लिए EC को अस्थायी रूप से Quiet/Balanced पर लाता है (मोड LED का रंग बदल सकता है) और लोड पर अपने आप Turbo/Performance पर वापस आ जाता है। मूल EC मोड और LED को अपरिवर्तित रखने के लिए इसे बंद करें।";

        Spanish["Mode Button Action"] = "Acción del botón de modo";
        Spanish["Cycle Modes"] = "Alternar modos";
        Spanish["Toggle Turbo"] = "Activar/desactivar Turbo";
        Spanish["Step Down EC Mode at Idle"] = "Reducir modo EC en reposo";
        Spanish["In Performance or Turbo mode, temporarily steps the EC down to Quiet/Balanced while idle so fans stay quiet (the chassis Mode LED may change color) and automatically restores Turbo/Performance under load. Turn off to keep the native EC mode and LED unchanged."] = "En modo Rendimiento o Turbo, reduce temporalmente el EC a Silencioso/Equilibrado en reposo para mantener los ventiladores silenciosos (el LED de modo puede cambiar de color) y restaura Turbo/Rendimiento automáticamente bajo carga. Desactívalo para mantener sin cambios el modo EC nativo y el LED.";

        French["Mode Button Action"] = "Action du bouton Mode";
        French["Cycle Modes"] = "Parcourir les modes";
        French["Toggle Turbo"] = "Basculer Turbo";
        French["Step Down EC Mode at Idle"] = "Abaisser le mode EC au repos";
        French["In Performance or Turbo mode, temporarily steps the EC down to Quiet/Balanced while idle so fans stay quiet (the chassis Mode LED may change color) and automatically restores Turbo/Performance under load. Turn off to keep the native EC mode and LED unchanged."] = "En mode Performance ou Turbo, abaisse temporairement l'EC en Silencieux/Équilibré au repos pour garder les ventilateurs silencieux (la LED Mode peut changer de couleur) et restaure automatiquement Turbo/Performance en charge. Désactivez cette option pour conserver le mode EC natif et la LED inchangés.";
    }

    private static void AddNitroFanEntries(
        UiTextTable table,
        string curveTip,
        string zeroFanStop,
        string zeroCapable,
        string directEcSmoothTitle,
        string directEcStepsTitle,
        string directEcTip,
        string directEcZeroStopFmt,
        string directEcActiveFmt,
        string calibrateAutoTip,
        string directEcTestBtn,
        string directEcTestTip,
        string acousticBalanceTitle,
        string acousticBalanceTip,
        string idleBehaviorTitle,
        string idleBehaviorTip,
        string idleOptZero,
        string idleOptAuto,
        string idleOptMinManual,
        string advDiagHeader)
    {
        table["Solid line = your custom curve; dashed line = factory EC reference. Drag points to adjust; double-click to add, right-click to remove."] = curveTip;
        table["0 RPM -> Fan Stop (0 RPM)"] = zeroFanStop;
        table["0 RPM Capable"] = zeroCapable;
        table["Direct EC Smooth Fan Control"] = directEcSmoothTitle;
        table["Direct EC {0}-Step Fan Control"] = directEcStepsTitle;
        table["Bypass coarse WMI 10% gears and 3000 RPM kick-zone on verified Compal EC laptops with smooth N-step PWM control and automatic thermal/exit safety restore."] = directEcTip;
        table["0 RPM -> Direct-EC Fan Stop (0/{0})"] = directEcZeroStopFmt;
        table["Direct-EC {0}-Step Active"] = directEcActiveFmt;
        table["Automatically verify your laptop's best supported fan control (Compal Direct-EC PWM or WMI) and calibrate real RPM-to-duty response with zero extra setup."] = calibrateAutoTip;
        table["Direct-EC Test"] = directEcTestBtn;
        table["Run a gentle 11-second AN515-58 Direct-EC verification (15/79 -> 0/79 -> Auto restore; never commands Max)."] = directEcTestTip;
        table["Acoustic Fan Balancing (Cross-Cooling)"] = acousticBalanceTitle;
        table["Asymmetrically raises the slower fan to assist cooling across shared heatpipes and gently trims peak fan RPM for quieter acoustics, keeping a 200 RPM anti-beat offset and disengaging trim at high temperatures (CPU ≥ 88°C / GPU ≥ 82°C)."] = acousticBalanceTip;
        table["Idle Fan Behavior"] = idleBehaviorTitle;
        table["Choose what fans do when the curve targets 0 RPM: true 0 RPM stop (when supported), silent EC Auto, or minimum manual RPM. Each fan follows its own curve, so the GPU fan can stop alone."] = idleBehaviorTip;
        table["0 RPM (Fan Stop)"] = idleOptZero;
        table["Silent EC Auto"] = idleOptAuto;
        table["Minimum Manual RPM"] = idleOptMinManual;
        table["Advanced & Diagnostics"] = advDiagHeader;
    }
}
