using System.Collections.Generic;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    private static void AddCompetitiveFeaturesLocalization()
    {
        AddCompetitive(Chinese,
            antiCheatTitle: "反作弊安全模式",
            antiCheatTip: "在纯用户空间运行，不加载任何内核驱动（禁用 PawnIO MSR 和 Direct-EC MMIO），以最大程度兼容严格的内核级反作弊系统。",
            stopServices: "停止服务",
            stopServicesTip: "停止并禁用冲突的 Acer OEM 服务，以防止 EC、风扇和快捷键冲突。",
            dismiss: "忽略",
            dismissStartupTip: "关闭此启动验证警告。",
            learnModeKeyTitle: "学习模式键",
            learnModeKeyTip: "点击“学习”，然后按下笔记本的物理模式键或 Turbo 键即可自动绑定（10 秒超时）。",
            learnAction: "学习",
            listeningAction: "正在监听...",
            clearAction: "清除",
            defaultAutoDetect: "默认（自动检测）",
            automationTitle: "自动化规则",
            automationTip: "根据交流电源、外接显示器、时间段或运行中的应用，自动执行已保存的电源、刷新率、风扇和灯光规则。",
            antiCheatEnabledMsg: "已启用反作弊安全模式（纯用户空间；内核驱动已禁用）。",
            antiCheatDisabledMsg: "已禁用反作弊安全模式（内核驱动已重新启用）。",
            antiCheatBusyMsg: "风扇仍在使用中，无法更改反作弊安全模式。请将风扇设为自动后重试。");

        AddCompetitive(Hindi,
            antiCheatTitle: "एंटी-चीट सुरक्षित मोड",
            antiCheatTip: "सख्त कर्नेल एंटी-चीट सिस्टम के साथ अधिकतम संगतता के लिए किसी भी कर्नेल ड्राइवर (PawnIO MSR और Direct-EC MMIO अक्षम) के बिना शुद्ध यूज़रस्पेस में चलाएँ।",
            stopServices: "सेवाएँ रोकें",
            stopServicesTip: "EC, फ़ैन और हॉटकी टकराव को रोकने के लिए परस्पर विरोधी Acer OEM सेवाओं को रोकें और अक्षम करें।",
            dismiss: "बंद करें",
            dismissStartupTip: "इस स्टार्टअप सत्यापन चेतावनी को बंद करें।",
            learnModeKeyTitle: "मोड कुंजी सीखें",
            learnModeKeyTip: "सीखें पर क्लिक करें और फिर अपने लैपटॉप की भौतिक मोड या टर्बो कुंजी दबाकर उसे स्वतः बाइंड करें (10 सेकंड समय-सीमा)।",
            learnAction: "सीखें",
            listeningAction: "सुन रहा है...",
            clearAction: "साफ़ करें",
            defaultAutoDetect: "डिफ़ॉल्ट (स्वतः पहचान)",
            automationTitle: "स्वचालन नियम",
            automationTip: "AC पावर, बाहरी मॉनिटर, समय विंडो या चल रहे ऐप्स के आधार पर सहेजे गए पावर, रिफ़्रेश रेट, फ़ैन और लाइटिंग नियम स्वतः लागू करें।",
            antiCheatEnabledMsg: "एंटी-चीट सुरक्षित मोड सक्षम है (शुद्ध यूज़रस्पेस; कर्नेल ड्राइवर अक्षम)।",
            antiCheatDisabledMsg: "एंटी-चीट सुरक्षित मोड अक्षम है (कर्नेल ड्राइवर पुनः सक्षम)।",
            antiCheatBusyMsg: "पंखे अभी उपयोग में हैं, इसलिए एंटी-चीट सुरक्षित मोड नहीं बदला जा सका। पंखों को ऑटो पर सेट करके फिर से प्रयास करें।");

        AddCompetitive(Spanish,
            antiCheatTitle: "Modo seguro antitrampas",
            antiCheatTip: "Ejecuta en espacio de usuario puro sin cargar controladores del kernel (desactiva PawnIO MSR y Direct-EC MMIO) para máxima compatibilidad con sistemas antitrampas estrictos.",
            stopServices: "Detener servicios",
            stopServicesTip: "Detiene y desactiva los servicios OEM de Acer en conflicto para evitar problemas de EC, ventiladores y atajos.",
            dismiss: "Descartar",
            dismissStartupTip: "Descartar esta advertencia de verificación de inicio.",
            learnModeKeyTitle: "Aprender tecla de modo",
            learnModeKeyTip: "Pulsa Aprender y luego presiona la tecla física de Modo o Turbo de tu portátil para asignarla automáticamente (límite de 10 s).",
            learnAction: "Aprender",
            listeningAction: "Escuchando...",
            clearAction: "Borrar",
            defaultAutoDetect: "Predeterminado (autodetección)",
            automationTitle: "Reglas de automatización",
            automationTip: "Ejecuta automáticamente reglas guardadas de energía, frecuencia de actualización, ventiladores e iluminación según corriente CA, monitor externo, horario o aplicaciones activas.",
            antiCheatEnabledMsg: "Modo seguro antitrampas activado (espacio de usuario puro; controladores del kernel desactivados).",
            antiCheatDisabledMsg: "Modo seguro antitrampas desactivado (controladores del kernel reactivados).",
            antiCheatBusyMsg: "No se pudo cambiar el modo seguro antitrampas porque los ventiladores siguen en uso. Ponlos en Automático e inténtalo de nuevo.");

        AddCompetitive(French,
            antiCheatTitle: "Mode sans échec anti-triche",
            antiCheatTip: "Fonctionne en espace utilisateur pur sans charger de pilotes noyau (désactive PawnIO MSR et Direct-EC MMIO) pour une compatibilité maximale avec les systèmes anti-triche stricts.",
            stopServices: "Arrêter les services",
            stopServicesTip: "Arrête et désactive les services OEM Acer en conflit afin d'éviter les conflits EC, ventilateurs et raccourcis.",
            dismiss: "Ignorer",
            dismissStartupTip: "Ignorer cet avertissement de vérification au démarrage.",
            learnModeKeyTitle: "Apprendre la touche Mode",
            learnModeKeyTip: "Cliquez sur Apprendre puis appuyez sur la touche physique Mode ou Turbo de votre PC portable pour l'associer automatiquement (délai de 10 s).",
            learnAction: "Apprendre",
            listeningAction: "Écoute...",
            clearAction: "Effacer",
            defaultAutoDetect: "Par défaut (détection auto)",
            automationTitle: "Règles d'automatisation",
            automationTip: "Exécute automatiquement les règles enregistrées d'alimentation, de taux de rafraîchissement, de ventilateurs et d'éclairage selon le secteur, un écran externe, une plage horaire ou les applications actives.",
            antiCheatEnabledMsg: "Mode sans échec anti-triche activé (espace utilisateur pur ; pilotes noyau désactivés).",
            antiCheatDisabledMsg: "Mode sans échec anti-triche désactivé (pilotes noyau réactivés).",
            antiCheatBusyMsg: "Impossible de modifier le mode sans échec anti-triche car les ventilateurs sont encore utilisés. Réglez-les sur Auto et réessayez.");

        AddCompetitive(Turkish,
            antiCheatTitle: "Anti-Cheat Güvenli Modu",
            antiCheatTip: "Katı çekirdek düzeyindeki anti-cheat sistemleriyle tam uyumluluk için hiçbir çekirdek sürücüsü yüklemeden saf kullanıcı alanında çalışır (PawnIO MSR ve Direct-EC MMIO devre dışı bırakılır).",
            stopServices: "Servisleri Durdur",
            stopServicesTip: "EC, fan ve kısayol çakışmalarını önlemek için çakışan Acer OEM servislerini durdurur ve devre dışı bırakır.",
            dismiss: "Kapat",
            dismissStartupTip: "Bu başlangıç doğrulama uyarısını kapat.",
            learnModeKeyTitle: "Mod Tuşunu Öğren",
            learnModeKeyTip: "Öğren'e basın ve ardından otomatik olarak atamak için dizüstü bilgisayarınızın fiziksel Mod veya Turbo tuşuna basın (10 sn zaman aşımı).",
            learnAction: "Öğren",
            listeningAction: "Dinleniyor...",
            clearAction: "Temizle",
            defaultAutoDetect: "Varsayılan (Otomatik Algıla)",
            automationTitle: "Otomasyon Kuralları",
            automationTip: "AC gücü, harici monitör, zaman aralığı veya çalışan uygulamalara göre kayıtlı güç, yenileme hızı, fan ve aydınlatma kurallarını otomatik olarak uygular.",
            antiCheatEnabledMsg: "Anti-Cheat Güvenli Modu etkinleştirildi (saf kullanıcı alanı; çekirdek sürücüleri devre dışı).",
            antiCheatDisabledMsg: "Anti-Cheat Güvenli Modu devre dışı bırakıldı (çekirdek sürücüleri yeniden etkinleştirildi).",
            antiCheatBusyMsg: "Fanlar hâlâ kullanımda olduğu için Anti-Cheat Güvenli Modu değiştirilemedi. Fanları Otomatik'e alıp tekrar deneyin.");
    }

    private static void AddCompetitive(
        Dictionary<string, string> t,
        string antiCheatTitle,
        string antiCheatTip,
        string stopServices,
        string stopServicesTip,
        string dismiss,
        string dismissStartupTip,
        string learnModeKeyTitle,
        string learnModeKeyTip,
        string learnAction,
        string listeningAction,
        string clearAction,
        string defaultAutoDetect,
        string automationTitle,
        string automationTip,
        string antiCheatEnabledMsg,
        string antiCheatDisabledMsg,
        string antiCheatBusyMsg)
    {
        t["Anti-Cheat Safe Mode"] = antiCheatTitle;
        t["Run in pure userspace without loading any kernel drivers (disables PawnIO MSR and Direct-EC MMIO) for maximum compatibility with strict kernel anti-cheat systems."] = antiCheatTip;
        t["Stop Services"] = stopServices;
        t["Stop and disable conflicting Acer OEM services to prevent EC, fan, and hotkey contention."] = stopServicesTip;
        t["Dismiss"] = dismiss;
        t["Dismiss this startup verification warning."] = dismissStartupTip;
        t["Learn Mode Key"] = learnModeKeyTitle;
        t["Press Learn and then press your laptop's physical Mode or Turbo key to bind it automatically (10s timeout)."] = learnModeKeyTip;
        t["Learn"] = learnAction;
        t["Listening..."] = listeningAction;
        t["Clear"] = clearAction;
        t["Default (Auto-Detect)"] = defaultAutoDetect;
        t["Automation Rules"] = automationTitle;
        t["Automatically run saved power, refresh rate, fan, and lighting rules based on AC power, external monitor, time window, or running apps."] = automationTip;
        t["Anti-Cheat Safe Mode enabled (pure userspace; kernel drivers disabled)."] = antiCheatEnabledMsg;
        t["Anti-Cheat Safe Mode disabled (kernel drivers re-enabled)."] = antiCheatDisabledMsg;
        t["Anti-Cheat Safe Mode could not be changed because the fans are still in use. Set fans to Auto and try again."] = antiCheatBusyMsg;
    }
}
