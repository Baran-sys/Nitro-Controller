namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    internal const string NoLimitEn = "No limit";
    internal const string CpuSpeedLimitEn = "CPU Speed Limit";
    internal const string CpuSpeedLimitTipEn = "Highest CPU clock speed, on battery and charger. A lower limit means less heat and noise, but less performance. Applied at once; the earlier Windows value returns when the app closes.";
    internal const string GameCpuSpeedLimitTipEn = "Used while this game runs. Default follows the tuning window.";
    internal const string CpuSpeedLimitFailedEn = "The CPU speed limit could not be changed.";
    internal const string HeatWarningTitleEn = "High Temperature Warning";
    internal const string HeatWarningTipEn = "Show a notification when the CPU stays at 95°C or higher for 30 seconds, at most once every 10 minutes.";
    internal const string HeatWarningEn = "The CPU has been at {0}°C or higher for {1} seconds. Check the fans and vents.";

    private static void AddCpuSpeedAndHeat()
    {
        AddAll(NoLimitEn, tr: "Sınır yok", zh: "无限制", hi: "कोई सीमा नहीं", es: "Sin límite", fr: "Aucune limite");
        AddAll(CpuSpeedLimitEn, tr: "İşlemci Hız Sınırı", zh: "CPU 频率上限", hi: "CPU गति सीमा", es: "Límite de velocidad de la CPU", fr: "Limite de vitesse du CPU");
        AddAll(CpuSpeedLimitTipEn,
            tr: "Pilde ve şarjda en yüksek işlemci saat hızı. Düşük sınır daha az ısı ve ses, ama daha az performans demektir. Hemen uygulanır; program kapanınca eski Windows değeri geri gelir.",
            zh: "电池和电源供电时的最高 CPU 频率。上限越低，发热和噪音越小，但性能也越低。立即生效；应用关闭后恢复原来的 Windows 设置。",
            hi: "बैटरी और चार्जर पर CPU की अधिकतम क्लॉक गति। कम सीमा से गर्मी और शोर घटता है, पर प्रदर्शन भी। तुरंत लागू होती है; ऐप बंद होने पर पहले का Windows मान लौट आता है।",
            es: "Velocidad máxima de la CPU, con batería y con cargador. Un límite más bajo reduce el calor y el ruido, pero también el rendimiento. Se aplica al instante; al cerrar la aplicación vuelve el valor anterior de Windows.",
            fr: "Fréquence maximale du CPU, sur batterie et sur secteur. Une limite plus basse réduit la chaleur et le bruit, mais aussi les performances. Appliquée aussitôt ; la valeur Windows précédente revient à la fermeture de l'application.");
        AddAll(GameCpuSpeedLimitTipEn,
            tr: "Bu oyun çalışırken kullanılır. Varsayılan, ince ayar penceresindeki sınırı izler.",
            zh: "此游戏运行时使用。“默认”遵循调校窗口中的上限。",
            hi: "यह गेम चलने पर उपयोग होती है। डिफ़ॉल्ट ट्यूनिंग विंडो की सीमा का पालन करता है।",
            es: "Se usa mientras se ejecuta este juego. El valor predeterminado sigue la ventana de ajustes.",
            fr: "Utilisée pendant ce jeu. La valeur par défaut suit la fenêtre de réglage.");
        AddAll(CpuSpeedLimitFailedEn, tr: "İşlemci hız sınırı değiştirilemedi.", zh: "无法更改 CPU 频率上限。", hi: "CPU गति सीमा नहीं बदली जा सकी।",
            es: "No se pudo cambiar el límite de velocidad de la CPU.", fr: "Impossible de modifier la limite de vitesse du CPU.");
        AddAll(HeatWarningTitleEn, tr: "Yüksek Sıcaklık Uyarısı", zh: "高温警告", hi: "उच्च तापमान चेतावनी", es: "Aviso de temperatura alta", fr: "Alerte de température élevée");
        AddAll(HeatWarningTipEn,
            tr: "İşlemci 30 saniye boyunca 95°C ve üstünde kalırsa bildirim göster; en fazla 10 dakikada bir.",
            zh: "CPU 持续 30 秒达到或超过 95°C 时显示通知，每 10 分钟最多一次。",
            hi: "CPU 30 सेकंड तक 95°C या अधिक रहे तो सूचना दिखाएँ; अधिकतम हर 10 मिनट में एक बार।",
            es: "Muestra un aviso cuando la CPU se mantiene a 95°C o más durante 30 segundos, como máximo una vez cada 10 minutos.",
            fr: "Affiche une notification lorsque le CPU reste à 95°C ou plus pendant 30 secondes, au maximum une fois toutes les 10 minutes.");
        AddAll(HeatWarningEn,
            tr: "İşlemci {1} saniyedir {0}°C ve üstünde. Fanları ve hava deliklerini kontrol et.",
            zh: "CPU 已持续 {1} 秒达到或超过 {0}°C。请检查风扇和通风口。",
            hi: "CPU {1} सेकंड से {0}°C या अधिक पर है। पंखे और वेंट जाँचें।",
            es: "La CPU lleva {1} segundos a {0}°C o más. Revisa los ventiladores y las rejillas.",
            fr: "Le CPU est à {0}°C ou plus depuis {1} secondes. Vérifiez les ventilateurs et les aérations.");
    }
}
