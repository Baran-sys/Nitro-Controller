namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    internal const string KeepPowerPlanEn = "Do not change";
    internal const string KeepPowerPlanNowEn = "Do not change (now: {0})";
    internal const string PowerPlanFailedEn = "The Windows power plan could not be selected.";

    private static void AddPowerPlans()
    {
        AddAll("Windows Power Plan",
            tr: "Windows Güç Planı", zh: "Windows 电源计划", hi: "Windows पावर प्लान",
            es: "Plan de energía de Windows", fr: "Mode de gestion Windows");
        AddAll("Windows power plan to select together with this performance mode. The list shows every plan on this computer, including the ones you added. Applied at once.",
            tr: "Bu performans moduyla birlikte seçilecek Windows güç planı. Listede sonradan ekledikleriniz dahil bu bilgisayardaki tüm planlar görünür. Hemen uygulanır.",
            zh: "与此性能模式一起选用的 Windows 电源计划。列表显示此电脑上的所有计划，包括您添加的计划。立即生效。",
            hi: "इस प्रदर्शन मोड के साथ चुना जाने वाला Windows पावर प्लान। सूची में इस कंप्यूटर के सभी प्लान दिखते हैं, आपके जोड़े हुए भी। तुरंत लागू होता है।",
            es: "Plan de energía de Windows que se selecciona con este modo de rendimiento. La lista muestra todos los planes de este equipo, incluidos los que añadió. Se aplica al instante.",
            fr: "Mode de gestion Windows sélectionné avec ce mode de performance. La liste affiche tous ceux de cet ordinateur, y compris ceux que vous avez ajoutés. Appliqué immédiatement.");
        AddAll(KeepPowerPlanEn,
            tr: "Değiştirme", zh: "不更改", hi: "न बदलें", es: "No cambiar", fr: "Ne pas changer");
        AddAll(KeepPowerPlanNowEn,
            tr: "Değiştirme (şu an: {0})", zh: "不更改（当前：{0}）", hi: "न बदलें (अभी: {0})",
            es: "No cambiar (ahora: {0})", fr: "Ne pas changer (actuel : {0})");
        AddAll("Windows offers the power mode only on plans based on Balanced.",
            tr: "Windows güç modu yalnızca Dengeli tabanlı planlarda çalışır.",
            zh: "Windows 仅在基于“平衡”的计划中提供电源模式。",
            hi: "Windows पावर मोड केवल संतुलित पर आधारित प्लान में मिलता है।",
            es: "Windows solo ofrece el modo de energía en planes basados en Equilibrado.",
            fr: "Windows ne propose le mode d'alimentation que pour les modes basés sur Utilisation normale.");
        AddAll(PowerPlanFailedEn,
            tr: "Windows güç planı seçilemedi.", zh: "无法选择 Windows 电源计划。", hi: "Windows पावर प्लान चुना नहीं जा सका।",
            es: "No se pudo seleccionar el plan de energía de Windows.", fr: "Impossible de sélectionner le mode de gestion Windows.");
    }
}
