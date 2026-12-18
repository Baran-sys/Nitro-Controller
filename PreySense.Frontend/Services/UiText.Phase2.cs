using System.Collections.Generic;

namespace PreySense.Frontend.Services;

internal static partial class UiText
{
    private static void AddPhase2Localization()
    {
        // ============================================================
        // TURKISH (tr-TR) — Complete coverage + terminology unification
        // Glossary: Overlay = Ekran Göstergesi | Static = Sabit | Power Limit = Güç Limiti | Battery = Pil
        // ============================================================
        Turkish["Overlay"] = "Ekran Göstergesi";
        Turkish["Static"] = "Sabit";
        Turkish["Power Limit"] = "Güç Limiti";
        Turkish["GPU Power Limit"] = "GPU Güç Limiti";
        Turkish["CPU Power Limits"] = "CPU Güç Limitleri";
        Turkish["GPU Power Limits"] = "GPU Güç Limitleri";
        Turkish["Platform Power Limit"] = "Platform Güç Limiti";
        Turkish["Target Power Limit"] = "Hedef Güç Limiti";
        Turkish["+ Add Slot"] = "+ Yuva Ekle";
        Turkish["Add Slot"] = "Yuva Ekle";
        Turkish["s"] = " sn";
        Turkish["Off"] = "Kapalı";
        Turkish["OFF"] = "Kapalı";
        Turkish["Monitor"] = "Monitör";
        Turkish["Mode Brightness"] = "Mod Parlaklığı";
        Turkish["Edit Mode Colors..."] = "Mod Renklerini Düzenle...";
        Turkish["PawnIO Driver"] = "PawnIO Sürücüsü";
        Turkish["Reduce Load"] = "Yükü Azalt";
        Turkish["Start"] = "Başlat";
        Turkish["Stop"] = "Durdur";
        Turkish["Enable"] = "Etkinleştir";
        Turkish["Pin Window"] = "Pencereyi Sabitle";

        // Updater & PawnIO progress/dialogs
        Turkish["Update Available"] = "Güncelleme Mevcut";
        Turkish["Update Now"] = "Şimdi Güncelle";
        Turkish["Later"] = "Sonra";
        Turkish["Download"] = "İndir";
        Turkish["Downloading Update"] = "Güncelleme İndiriliyor";
        Turkish["Downloading PreySense {0}..."] = "PreySense {0} indiriliyor...";
        Turkish["Verifying SHA-256..."] = "SHA-256 doğrulanıyor...";
        Turkish["Version {0} of PreySense is available (SHA-256 verified update ready)."] =
            "PreySense {0} sürümü mevcut (SHA-256 doğrulamalı otomatik güncelleme hazır).";
        Turkish["Version {0} of PreySense is available. Open GitHub Releases to download manually."] =
            "PreySense {0} sürümü mevcut. Elle indirmek için GitHub Sürümleri sayfasını açın.";
        Turkish[" — Update Check"] = " — Güncelleme Denetimi";
        Turkish["PreySense is up to date (v{0})."] = "PreySense güncel (v{0}).";
        Turkish["PreySense could not connect to GitHub. Please check your internet connection."] =
            "PreySense GitHub'a bağlanamadı. Lütfen internet bağlantınızı kontrol edin.";
        Turkish["Installing PawnIO"] = "PawnIO Kuruluyor";
        Turkish["Downloading official PawnIO installer..."] = "Resmi PawnIO kurulum dosyası indiriliyor...";
        Turkish["Verifying digital signature..."] = "Dijital imza doğrulanıyor...";

        // Battery states, health & calibration
        Turkish["Charging"] = "Şarj Oluyor";
        Turkish["Discharging"] = "Deşarj Oluyor";
        Turkish["Discharging on AC"] = "Adaptörde Deşarj Oluyor";
        Turkish["Idle"] = "Boşta";
        Turkish["Unavailable"] = "Kullanılamıyor";
        Turkish["Battery Calibration"] = "Pil Kalibrasyonu";
        Turkish["Calibration active"] = "Kalibrasyon etkin";
        Turkish["Calibration cancelled — AC adapter disconnected."] = "Kalibrasyon iptal edildi — güç adaptörü çıkarıldı.";
        Turkish["Battery calibration started (system will stay awake)."] = "Pil kalibrasyonu başlatıldı (sistem uyanık tutulacak).";
        Turkish["Battery calibration stopped."] = "Pil kalibrasyonu durduruldu.";
        Turkish["Battery calibration completed."] = "Pil kalibrasyonu tamamlandı.";
        Turkish["Connect the AC adapter before starting battery calibration."] = "Pil kalibrasyonunu başlatmadan önce güç adaptörünü takın.";
        Turkish["Power-Loss Safe Downgrade"] = "Güç Kesintisinde Güvenli Düşürme";
        Turkish["Keep Awake"] = "Uyanık Tut";
        Turkish["Mode Change Flash"] = "Mod Değişim Flaş Efekti";
        Turkish["Mode Toast Position"] = "Mod Bildirim Konumu";
        Turkish["Mode Toast Duration"] = "Mod Bildirim Süresi";
        Turkish["CPU Temp in Tray"] = "Tepside CPU Sıcaklığı";
        Turkish["LCD Overdrive"] = "LCD Overdrive";
        Turkish["DTS Audio Preset"] = "DTS Ses Ön Ayarı";
        Turkish["Zone Brightness"] = "Bölge Parlaklığı";
        Turkish["Ambient + Beat"] = "Ekran Ortamı + Ritim";
        Turkish["Reactive Typing"] = "Tuş Tepkili Işık";
        Turkish["Screen Ambient"] = "Ekran Ortamı";

        // Mode Toast positions & durations
        Turkish["Bottom Center"] = "Alt Orta";
        Turkish["Top Center"] = "Üst Orta";
        Turkish["Top Right"] = "Sağ Üst";
        Turkish["Bottom Right"] = "Sağ Alt";
        Turkish["1.0 s"] = "1,0 sn";
        Turkish["1.8 s"] = "1,8 sn";
        Turkish["2.5 s"] = "2,5 sn";
        Turkish["3.5 s"] = "3,5 sn";

        // Tray & Diagnostics & GPU
        Turkish["Disable Tray Icon"] = "Tepsi Simgesini Gizle";
        Turkish["Hiding the system tray icon removes the taskbar shortcut. You can still reopen PreySense using the Nitro/Predator hotkey or by launching PreySense.exe again.\n\nHide the tray icon?"] =
            "Sistem tepsisi simgesini gizlemek görev çubuğu kısayolunu kaldırır. PreySense'i yine Nitro/Predator tuşuyla veya PreySense.exe dosyasını tekrar çalıştırarak açabilirsiniz.\n\nTepsi simgesi gizlensin mi?";
        Turkish["Tray icon disabled."] = "Tepsi simgesi gizlendi.";
        Turkish["Tray icon enabled."] = "Tepsi simgesi etkinleştirildi.";
        Turkish["Direct-EC Safe Self-Test"] = "Direct-EC Güvenli Öz-Test";
        Turkish["Cannot switch to iGPU Only while an active display or external monitor is connected to the NVIDIA GPU. Disconnect the external monitor first."] =
            "NVIDIA GPU'ya bağlı etkin bir ekran veya harici monitör varken Yalnızca iGPU moduna geçilemez. Önce harici monitörü çıkarın.";
        Turkish["dGPU Processes Active"] = "Etkin dGPU Süreçleri";
        Turkish["Switch Anyway"] = "Yine de Geç";
        Turkish["One-Time 100% Charge"] = "Tek Seferlik %100 Şarj";
        Turkish["Keyboard Backlight Off"] = "Klavye Işığını Kapat";
        Turkish["Boot Sound"] = "Açılış Sesi";
        Turkish["Active dGPU Processes"] = "Etkin dGPU Süreçleri";
        Turkish["Win Key Lock"] = "Win Tuşu Kilidi";
        Turkish["Touchpad Lock"] = "Touchpad Kilidi";
        Turkish["Manual Fan Control"] = "Manuel Fan Kontrolü";
        Turkish["Quick Actions"] = "Hızlı İşlemler";
        Turkish["Hardware Diagnostics"] = "Donanım Tanılama";
        Turkish["Diagnostic Bundle"] = "Tanılama Paketi";
        Turkish["Export ZIP"] = "ZIP Dışa Aktar";
        Turkish["Advanced & Diagnostics"] = "Gelişmiş ve Tanılama";
        Turkish["Adaptive Idle Polling"] = "Uyarlanabilir Boşta Yoklama";
        Turkish["Fan Diagnostic Log"] = "Fan Tanılama Günlüğü";
        Turkish["Acer Services"] = "Acer Servisleri";
        Turkish["Import Settings"] = "Ayarları İçe Aktar";
        Turkish["Export Settings"] = "Ayarları Dışa Aktar";
        Turkish["Check for Updates"] = "Güncellemeleri Denetle";
        Turkish["Dismiss this notice."] = "Bu bildirimi kapat.";

        // Core new keys for Chinese, Hindi, Spanish, French
        AddSharedPhase2(Chinese, "+ 添加栏", "更新可用", "立即更新", "稍后", "下载", "正在下载更新", "正在验证 SHA-256...",
            "充电中", "放电中", "交流供电下放电", "空闲", "不可用", "模式亮度", "编辑模式颜色...", "显示器", "开始", "停止", "降低负载",
            "关闭此通知。", "PawnIO 驱动", "安装官方微软签名的 PawnIO 驱动，以启用 CPU 遥测、PL1/PL2 功耗限制和 PROCHOT 控制。",
            "English", "简体中文", "हिन्दी", "Español", "Français", "Türkçe");
        AddSharedPhase2(Hindi, "+ स्लॉट जोड़ें", "अपडेट उपलब्ध", "अभी अपडेट करें", "बाद में", "डाउनलोड", "अपडेट डाउनलोड हो रहा है", "SHA-256 सत्यापित हो रहा है...",
            "चार्ज हो रहा है", "डिस्चार्ज हो रहा है", "AC पर डिस्चार्ज", "निष्क्रिय", "उपलब्ध नहीं", "मोड चमक", "मोड रंग संपादित करें...", "मॉनिटर", "शुरू करें", "रोकें", "लोड कम करें",
            "इस सूचना को बंद करें।", "PawnIO ड्राइवर", "CPU टेलीमेट्री, PL1/PL2 पावर लिमिट और PROCHOT नियंत्रण के लिए आधिकारिक Microsoft-साइन PawnIO ड्राइवर इंस्टॉल करें।",
            "English", "简体中文", "हिन्दी", "Español", "Français", "Türkçe");
        AddSharedPhase2(Spanish, "+ Añadir ranura", "Actualización disponible", "Actualizar ahora", "Más tarde", "Descargar", "Descargando actualización", "Verificando SHA-256...",
            "Cargando", "Descargando", "Descargando con CA", "Inactivo", "No disponible", "Brillo de modo", "Editar colores de modo...", "Monitor", "Iniciar", "Detener", "Reducir carga",
            "Descartar este aviso.", "Controlador PawnIO", "Instala el controlador oficial PawnIO firmado por Microsoft para telemetría de CPU, límites PL1/PL2 y control PROCHOT.",
            "English", "简体中文", "हिन्दी", "Español", "Français", "Türkçe");
        AddSharedPhase2(French, "+ Ajouter un emplacement", "Mise à jour disponible", "Mettre à jour", "Plus tard", "Télécharger", "Téléchargement de la mise à jour", "Vérification SHA-256...",
            "En charge", "Décharge", "Décharge sur secteur", "Inactif", "Indisponible", "Luminosité du mode", "Modifier les couleurs de mode...", "Moniteur", "Démarrer", "Arrêter", "Réduire la charge",
            "Fermer cette notification.", "Pilote PawnIO", "Installe le pilote officiel PawnIO signé par Microsoft pour la télémétrie CPU, les limites PL1/PL2 et le contrôle PROCHOT.",
            "English", "简体中文", "हिन्दी", "Español", "Français", "Türkçe");
        Turkish["Install the official Microsoft-signed PawnIO driver for CPU telemetry, PL1/PL2 power limits, and PROCHOT control."] =
            "CPU telemetrisi, PL1/PL2 güç limitleri ve PROCHOT kontrolü için resmi Microsoft imzalı PawnIO sürücüsünü kurar.";
        Turkish["简体中文"] = "简体中文";
        Turkish["हिन्दी"] = "हिन्दी";
        Turkish["Español"] = "Español";
        Turkish["Français"] = "Français";
        Turkish["Türkçe"] = "Türkçe";
    }

    private static void AddSharedPhase2(
        Dictionary<string, string> t,
        string addSlot, string updateAvail, string updateNow, string later, string download,
        string downloading, string verifying, string charging, string discharging, string dischargingAc,
        string idle, string unavail, string modeBright, string editModeColors, string monitor,
        string start, string stop, string reduceLoad,
        string dismissNotice, string pawnIoDriver, string pawnIoTooltip,
        string langEn, string langZh, string langHi, string langEs, string langFr, string langTr)
    {
        t["+ Add Slot"] = addSlot;
        t["Update Available"] = updateAvail;
        t["Update Now"] = updateNow;
        t["Later"] = later;
        t["Download"] = download;
        t["Downloading Update"] = downloading;
        t["Verifying SHA-256..."] = verifying;
        t["Charging"] = charging;
        t["Discharging"] = discharging;
        t["Discharging on AC"] = dischargingAc;
        t["Idle"] = idle;
        t["Unavailable"] = unavail;
        t["Mode Brightness"] = modeBright;
        t["Edit Mode Colors..."] = editModeColors;
        t["Monitor"] = monitor;
        t["Start"] = start;
        t["Stop"] = stop;
        t["Reduce Load"] = reduceLoad;
        t["Dismiss this notice."] = dismissNotice;
        t["PawnIO Driver"] = pawnIoDriver;
        t["Install the official Microsoft-signed PawnIO driver for CPU telemetry, PL1/PL2 power limits, and PROCHOT control."] = pawnIoTooltip;
        t["English"] = langEn;
        t["简体中文"] = langZh;
        t["हिन्दी"] = langHi;
        t["Español"] = langEs;
        t["Français"] = langFr;
        t["Türkçe"] = langTr;
    }
}
