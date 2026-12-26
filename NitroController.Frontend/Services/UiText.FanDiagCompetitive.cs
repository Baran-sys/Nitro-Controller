using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    [ModuleInitializer]
    internal static void RegisterFanDiagCompetitiveLocalization()
    {
        AddFanDiagCompetitiveLocalization();
    }

    private static void AddFanDiagCompetitiveLocalization()
    {
        AddFanDiagCompetitiveEntries(
            Chinese,
            linkTempTitle: "联动 CPU 与 GPU 温度（最高传感器）",
            linkTempTip: "CPU 和 GPU 风扇曲线均跟踪 Max(CPU, GPU) 温度，以便任一芯片升温时共享热管协同散热。",
            testCurveBtn: "测试曲线 (10s)",
            testCurveTip: "临时应用当前编辑的风扇曲线 10 秒以测试噪音与散热效果，随后自动恢复之前的风扇设置。",
            stopTestFmt: "停止测试 ({0}s)",
            copyGithubBtn: "复制 GitHub 问题报告",
            copyGithubTip: "生成包含系统信息、启动验证检查和最近 AutoAdapt 日志的脱敏 Markdown 诊断报告，方便提交 GitHub Issue。",
            copiedBtn: "已复制！",
            copiedGithubStatus: "已将 GitHub Issue Markdown 报告复制到剪贴板。",
            copyFailedFmt: "复制失败：{0}");

        AddFanDiagCompetitiveEntries(
            Hindi,
            linkTempTitle: "CPU और GPU तापमान लिंक करें (अधिकतम सेंसर)",
            linkTempTip: "CPU और GPU दोनों फैन कर्व Max(CPU, GPU) तापमान का अनुसरण करते हैं ताकि किसी भी चिप के गर्म होने पर साझा हीटपाइप साथ में कूलिंग करें।",
            testCurveBtn: "कर्व परीक्षण (10s)",
            testCurveTip: "शोर और कूलिंग जांचने के लिए संपादित फैन कर्व को 10 सेकंड के लिए अस्थायी रूप से लागू करें, फिर स्वतः पिछली फैन सेटिंग पर लौटें।",
            stopTestFmt: "परीक्षण रोकें ({0}s)",
            copyGithubBtn: "GitHub Issue रिपोर्ट कॉपी करें",
            copyGithubTip: "GitHub इश्यू के लिए सिस्टम जानकारी, सत्यापन जांच और हाल के AutoAdapt लॉग के साथ सैनिटाइज़्ड Markdown निदान रिपोर्ट बनाएं।",
            copiedBtn: "कॉपी किया गया!",
            copiedGithubStatus: "GitHub Issue Markdown रिपोर्ट क्लिपबोर्ड पर कॉपी की गई।",
            copyFailedFmt: "कॉपी विफल: {0}");

        AddFanDiagCompetitiveEntries(
            Spanish,
            linkTempTitle: "Vincular temp. CPU y GPU (Sensor máx.)",
            linkTempTip: "Las curvas de ventilador de CPU y GPU siguen la temperatura Max(CPU, GPU) para que los heatpipes compartidos enfríen juntos cuando cualquiera se caliente.",
            testCurveBtn: "Probar curva (10s)",
            testCurveTip: "Aplica temporalmente la curva editada durante 10 segundos para probar ruido y refrigeración, y revierte automáticamente a los ajustes anteriores.",
            stopTestFmt: "Detener prueba ({0}s)",
            copyGithubBtn: "Copiar informe de GitHub",
            copyGithubTip: "Genera un informe diagnóstico en Markdown sanitizado con información del sistema, comprobaciones de inicio y registros AutoAdapt recientes para GitHub.",
            copiedBtn: "¡Copiado!",
            copiedGithubStatus: "Informe Markdown de GitHub copiado al portapapeles.",
            copyFailedFmt: "Error al copiar: {0}");

        AddFanDiagCompetitiveEntries(
            French,
            linkTempTitle: "Lier temp. CPU et GPU (Capteur max)",
            linkTempTip: "Les courbes des ventilateurs CPU et GPU suivent la température Max(CPU, GPU) afin que les caloducs partagés refroidissent ensemble dès qu'une puce chauffe.",
            testCurveBtn: "Tester la courbe (10s)",
            testCurveTip: "Applique temporairement la courbe modifiée pendant 10 secondes pour tester le bruit et le refroidissement, puis restaure automatiquement vos réglages précédents.",
            stopTestFmt: "Arrêter le test ({0}s)",
            copyGithubBtn: "Copier le rapport GitHub",
            copyGithubTip: "Génère un rapport de diagnostic Markdown anonymisé avec infos système, vérifications au démarrage et journaux AutoAdapt récents pour GitHub.",
            copiedBtn: "Copié !",
            copiedGithubStatus: "Rapport Markdown GitHub copié dans le presse-papiers.",
            copyFailedFmt: "Échec de la copie : {0}");

        AddFanDiagCompetitiveEntries(
            Turkish,
            linkTempTitle: "CPU ve GPU Sıcaklığını Bağla (Maks. Sensör)",
            linkTempTip: "Herhangi bir yonga ısındığında ortak ısı borularının birlikte soğutulması için hem CPU hem GPU fan eğrileri Max(CPU, GPU) sıcaklığını takip eder.",
            testCurveBtn: "Eğriyi Test Et (10s)",
            testCurveTip: "Ses ve soğutmayı test etmek için düzenlenen fan eğrisini 10 saniyeliğine geçici olarak uygular, ardından önceki fan ayarlarınıza otomatik olarak geri döner.",
            stopTestFmt: "Testi Durdur ({0}s)",
            copyGithubBtn: "GitHub Sorun Raporunu Kopyala",
            copyGithubTip: "GitHub sorun bildirimi için sistem bilgileri, başlangıç doğrulama kontrolleri ve son AutoAdapt günlüklerini içeren anonimleştirilmiş Markdown tanılama raporu oluşturur.",
            copiedBtn: "Kopyalandı!",
            copiedGithubStatus: "GitHub Sorun Markdown raporu panoya kopyalandı.",
            copyFailedFmt: "Kopyalama başarısız: {0}");
    }

    private static void AddFanDiagCompetitiveEntries(
        Dictionary<string, string> table,
        string linkTempTitle,
        string linkTempTip,
        string testCurveBtn,
        string testCurveTip,
        string stopTestFmt,
        string copyGithubBtn,
        string copyGithubTip,
        string copiedBtn,
        string copiedGithubStatus,
        string copyFailedFmt)
    {
        table["Link CPU & GPU Temp (Max Sensor)"] = linkTempTitle;
        table["Both CPU and GPU fan curves track Max(CPU, GPU) temperature so shared heatpipes cool together when either chip heats up."] = linkTempTip;
        table["Test Curve (10s)"] = testCurveBtn;
        table["Temporarily apply the edited fan curve for 10 seconds to test noise and cooling, then automatically revert to your previous fan settings."] = testCurveTip;
        table["Stop Test ({0}s)"] = stopTestFmt;
        table["Copy GitHub Issue Report"] = copyGithubBtn;
        table["Build a sanitized Markdown diagnostic report with system info, verification checks, and recent AutoAdapt logs for GitHub issues."] = copyGithubTip;
        table["Copied!"] = copiedBtn;
        table["Copied GitHub Issue Markdown report to clipboard."] = copiedGithubStatus;
        table["Copy failed: {0}"] = copyFailedFmt;
    }
}
