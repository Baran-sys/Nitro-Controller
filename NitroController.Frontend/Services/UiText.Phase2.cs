using System.Collections.Generic;

namespace NitroController.Frontend.Services;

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
        Turkish["Downloading Nitro-Controller {0}..."] = "Nitro-Controller {0} indiriliyor...";
        Turkish["Verifying SHA-256..."] = "SHA-256 doğrulanıyor...";
        Turkish["Version {0} of Nitro-Controller is available (SHA-256 verified update ready)."] =
            "Nitro-Controller {0} sürümü mevcut (SHA-256 doğrulamalı otomatik güncelleme hazır).";
        Turkish["Version {0} of Nitro-Controller is available. Open GitHub Releases to download manually."] =
            "Nitro-Controller {0} sürümü mevcut. Elle indirmek için GitHub Sürümleri sayfasını açın.";
        Turkish[" — Update Check"] = " — Güncelleme Denetimi";
        Turkish["Nitro-Controller is up to date (v{0})."] = "Nitro-Controller güncel (v{0}).";
        Turkish["Nitro-Controller could not connect to GitHub. Please check your internet connection."] =
            "Nitro-Controller GitHub'a bağlanamadı. Lütfen internet bağlantınızı kontrol edin.";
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
        Turkish["Hiding the system tray icon removes the taskbar shortcut. You can still reopen Nitro-Controller using the Nitro/Predator hotkey or by launching NitroController.exe again.\n\nHide the tray icon?"] =
            "Sistem tepsisi simgesini gizlemek görev çubuğu kısayolunu kaldırır. Nitro-Controller'i yine Nitro/Predator tuşuyla veya NitroController.exe dosyasını tekrar çalıştırarak açabilirsiniz.\n\nTepsi simgesi gizlensin mi?";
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
        Turkish["Pin window open so it does not auto-hide when focus moves to another app."] =
            "Odak başka bir uygulamaya geçtiğinde otomatik gizlenmemesi için pencereyi sabitler.";
        Turkish["Temporarily charge to 100% once for travel, then automatically restore the 80% limit when full or unplugged."] =
            "Seyahat için tek seferlik %100'e kadar şarj eder; dolduğunda veya fiş çekildiğinde otomatik olarak %80 sınırına döner.";
        Turkish["Quickly turn keyboard backlight completely off without erasing your saved colors."] =
            "Kayıtlı renklerinizi silmeden klavye arka ışığını hızlıca kapatır.";
        Turkish["Disable the Windows key while gaming to prevent accidental Start menu popups."] =
            "Oyun sırasında yanlışlıkla Başlat menüsünün açılmasını önlemek için Windows tuşunu devre dışı bırakır.";
        Turkish["Global Hotkey (Ctrl+Alt+P)"] = "Genel Kısayol (Ctrl+Alt+P)";
        Turkish["Allow toggling Nitro-Controller from any keyboard using Ctrl+Alt+P in addition to the Nitro/Predator key."] =
            "Nitro/Predator tuşuna ek olarak herhangi bir klavyeden Ctrl+Alt+P ile Nitro-Controller'i açıp kapatmaya izin verir.";
        Turkish["Toggle Acer BIOS startup animation and boot sound on supported models."] =
            "Destekleyen modellerde Acer BIOS açılış animasyonunu ve açılış sesini açıp kapatır.";
        Turkish["Fan Mode Override"] = "Fan Modu Geçersiz Kılma";
        Turkish["Optional fan behavior override while this game is active (Default uses the mode's saved fan profile)."] =
            "Bu oyun etkinken isteğe bağlı fan davranışı geçersiz kılması (Varsayılan, modun kayıtlı fan profilini kullanır).";
        Turkish["Turn off keyboard lighting while this game is running and restore it on exit."] =
            "Bu oyun çalışırken klavye aydınlatmasını kapatır ve çıkışta geri yükler.";
        Turkish["Default"] = "Varsayılan";
        Turkish["Window pinned open."] = "Pencere sabitlendi.";
        Turkish["Window auto-hide restored."] = "Pencere otomatik gizleme geri yüklendi.";
        Turkish["Windows key locked."] = "Windows tuşu kilitlendi.";
        Turkish["Windows key unlocked."] = "Windows tuşu kilidi açıldı.";
        Turkish["One-time 100% charge active — will return to 80% automatically when full or unplugged."] =
            "Tek seferlik %100 şarj etkin — dolduğunda veya fiş çekildiğinde otomatik %80 sınırına döner.";
        Turkish["One-time 100% charge cancelled; 80% limit restored."] = "Tek seferlik %100 şarj iptal edildi; %80 sınırı geri yüklendi.";
        Turkish["One-time 100% charge complete — 80% battery limit restored."] = "Tek seferlik %100 şarj tamamlandı — %80 pil sınırı geri yüklendi.";
        Turkish["General & Appearance"] = "Genel ve Görünüm";
        Turkish["Battery & Power"] = "Pil ve Güç";
        Turkish["Hardware & Audio"] = "Donanım ve Ses";
        Turkish["Controls & Notifications"] = "Kontroller ve Bildirimler";
        Turkish["Lock Key Indicators"] = "Kilit Tuşu Göstergeleri";
        Turkish["Show an on-screen notification when Caps Lock, Num Lock, Scroll Lock, or Insert is toggled."] =
            "Caps Lock, Num Lock, Scroll Lock veya Insert tuşuna basıldığında ekranda bildirim gösterir.";
        Turkish["Caps Lock"] = "Caps Lock";
        Turkish["Num Lock"] = "Num Lock";
        Turkish["Scroll Lock"] = "Scroll Lock";
        Turkish["Insert"] = "Insert";
        Turkish["On"] = "Açık";
        Turkish["Theme, language, startup, tray"] = "Tema, dil, başlangıç, sistem tepsisi";
        Turkish["Charge limit, calibration, USB, power profiles"] = "Şarj sınırı, kalibrasyon, USB, güç profilleri";
        Turkish["Overdrive, DTS audio, lighting, boot sound"] = "Overdrive, DTS ses, aydınlatma, açılış sesi";
        Turkish["Hotkeys, lock keys, toasts, keep awake"] = "Kısayollar, kilit tuşları, bildirimler, uyanık tut";
        Turkish["Diagnostics, dGPU sentinel, logs, backup"] = "Tanılama, dGPU takip, günlükler, yedekleme";
        Turkish["Keyboard Brightness"] = "Klavye Parlaklığı";
        Turkish["Keyboard Brightness Step"] = "Klavye Parlaklık Adımı";
        Turkish["Choose the percentage step used when adjusting keyboard backlight brightness with Fn keys."] =
            "Fn tuşlarıyla klavye arka ışığı parlaklığını değiştirirken kullanılacak yüzde adımını seçer.";

        Chinese["General & Appearance"] = "常规与外观";
        Chinese["Battery & Power"] = "电池与电源";
        Chinese["Hardware & Audio"] = "硬件与音频";
        Chinese["Controls & Notifications"] = "控制与通知";
        Chinese["Lock Key Indicators"] = "锁定键指示器";
        Chinese["Show an on-screen notification when Caps Lock, Num Lock, Scroll Lock, or Insert is toggled."] =
            "切换 Caps Lock、Num Lock、Scroll Lock 或 Insert 时显示屏幕提示。";
        Chinese["Caps Lock"] = "Caps Lock";
        Chinese["Num Lock"] = "Num Lock";
        Chinese["Scroll Lock"] = "Scroll Lock";
        Chinese["Insert"] = "Insert";
        Chinese["On"] = "开启";
        Chinese["Theme, language, startup, tray"] = "主题、语言、开机启动与托盘";
        Chinese["Charge limit, calibration, USB, power profiles"] = "充电限制、校准、USB 供电与电源配置";
        Chinese["Overdrive, DTS audio, lighting, boot sound"] = "响应加速、DTS 音效、灯光与开机音效";
        Chinese["Hotkeys, lock keys, toasts, keep awake"] = "快捷键、锁定键提示、弹窗与常亮";
        Chinese["Diagnostics, dGPU sentinel, logs, backup"] = "硬件诊断、独显进程、日志与备份";
        Chinese["Keyboard Brightness"] = "键盘亮度";
        Chinese["Keyboard Brightness Step"] = "键盘亮度步进";
        Chinese["Choose the percentage step used when adjusting keyboard backlight brightness with Fn keys."] =
            "选择使用 Fn 键调节键盘背光亮度时的百分比步进。";

        Hindi["General & Appearance"] = "सामान्य और रूप";
        Hindi["Battery & Power"] = "बैटरी और पावर";
        Hindi["Hardware & Audio"] = "हार्डवेयर और ऑडियो";
        Hindi["Controls & Notifications"] = "नियंत्रण और सूचनाएँ";
        Hindi["Lock Key Indicators"] = "लॉक कुंजी संकेतक";
        Hindi["Show an on-screen notification when Caps Lock, Num Lock, Scroll Lock, or Insert is toggled."] =
            "Caps Lock, Num Lock, Scroll Lock या Insert टॉगल होने पर स्क्रीन पर सूचना दिखाएँ।";
        Hindi["Caps Lock"] = "Caps Lock";
        Hindi["Num Lock"] = "Num Lock";
        Hindi["Scroll Lock"] = "Scroll Lock";
        Hindi["Insert"] = "Insert";
        Hindi["On"] = "चालू";
        Hindi["Theme, language, startup, tray"] = "थीम, भाषा, स्टार्टअप, ट्रे";
        Hindi["Charge limit, calibration, USB, power profiles"] = "चार्ज सीमा, कैलिब्रेशन, USB, पावर प्रोफ़ाइल";
        Hindi["Overdrive, DTS audio, lighting, boot sound"] = "ओवरड्राइव, DTS ऑडियो, लाइटिंग, बूट साउंड";
        Hindi["Hotkeys, lock keys, toasts, keep awake"] = "शॉर्टकट, लॉक कुंजी, टोस्ट, स्क्रीन चालू रखें";
        Hindi["Diagnostics, dGPU sentinel, logs, backup"] = "निदान, dGPU प्रक्रियाएँ, लॉग, बैकअप";
        Hindi["Keyboard Brightness"] = "कीबोर्ड चमक";
        Hindi["Keyboard Brightness Step"] = "कीबोर्ड चमक चरण";
        Hindi["Choose the percentage step used when adjusting keyboard backlight brightness with Fn keys."] =
            "Fn कुंजियों से कीबोर्ड बैकलाइट चमक बदलने पर उपयोग होने वाला प्रतिशत चरण चुनें।";

        Spanish["General & Appearance"] = "General y apariencia";
        Spanish["Battery & Power"] = "Batería y energía";
        Spanish["Hardware & Audio"] = "Hardware y audio";
        Spanish["Controls & Notifications"] = "Controles y notificaciones";
        Spanish["Lock Key Indicators"] = "Indicadores de teclas de bloqueo";
        Spanish["Show an on-screen notification when Caps Lock, Num Lock, Scroll Lock, or Insert is toggled."] =
            "Muestra una notificación en pantalla al activar o desactivar Bloq Mayús, Bloq Num, Bloq Despl o Insert.";
        Spanish["Caps Lock"] = "Bloq Mayús";
        Spanish["Num Lock"] = "Bloq Num";
        Spanish["Scroll Lock"] = "Bloq Despl";
        Spanish["Insert"] = "Insert";
        Spanish["On"] = "Activado";
        Spanish["Theme, language, startup, tray"] = "Tema, idioma, inicio, bandeja";
        Spanish["Charge limit, calibration, USB, power profiles"] = "Límite de carga, calibración, USB, perfiles";
        Spanish["Overdrive, DTS audio, lighting, boot sound"] = "Overdrive, audio DTS, iluminación, sonido de inicio";
        Spanish["Hotkeys, lock keys, toasts, keep awake"] = "Atajos, teclas de bloqueo, avisos, pantalla activa";
        Spanish["Diagnostics, dGPU sentinel, logs, backup"] = "Diagnóstico, procesos dGPU, registros, copia";
        Spanish["Keyboard Brightness"] = "Brillo del teclado";
        Spanish["Keyboard Brightness Step"] = "Paso de brillo del teclado";
        Spanish["Choose the percentage step used when adjusting keyboard backlight brightness with Fn keys."] =
            "Elige el porcentaje de incremento al ajustar el brillo del teclado con las teclas Fn.";

        French["General & Appearance"] = "Général et apparence";
        French["Battery & Power"] = "Batterie et alimentation";
        French["Hardware & Audio"] = "Matériel et audio";
        French["Controls & Notifications"] = "Contrôles et notifications";
        French["Lock Key Indicators"] = "Indicateurs de touches de verrouillage";
        French["Show an on-screen notification when Caps Lock, Num Lock, Scroll Lock, or Insert is toggled."] =
            "Affiche une notification à l'écran lors de l'activation/désactivation de Verr. Maj, Verr. Num, Arrêt Défil ou Inser.";
        French["Caps Lock"] = "Verr. Maj";
        French["Num Lock"] = "Verr. Num";
        French["Scroll Lock"] = "Arrêt Défil";
        French["Insert"] = "Inser";
        French["On"] = "Activé";
        French["Theme, language, startup, tray"] = "Thème, langue, démarrage, zone de notification";
        French["Charge limit, calibration, USB, power profiles"] = "Limite de charge, calibrage, USB, profils";
        French["Overdrive, DTS audio, lighting, boot sound"] = "Overdrive, audio DTS, éclairage, son de démarrage";
        French["Hotkeys, lock keys, toasts, keep awake"] = "Raccourcis, verrouillage, notifications, veille";
        French["Diagnostics, dGPU sentinel, logs, backup"] = "Diagnostics, processus dGPU, journaux, sauvegarde";
        French["Keyboard Brightness"] = "Luminosité du clavier";
        French["Keyboard Brightness Step"] = "Palier de luminosité du clavier";
        French["Choose the percentage step used when adjusting keyboard backlight brightness with Fn keys."] =
            "Choisit le pourcentage utilisé lors du réglage de la luminosité du clavier avec les touches Fn.";

        // Add Phase 3 XAML keys to Chinese, Hindi, Spanish, French too so every language has 100% XAML coverage.
        AddPhase3Shared(Chinese, "固定窗口，切换到其他应用时不自动隐藏。", "单次 100% 充电", "临时充满至 100% 方便外出，充满或拔掉电源后自动恢复 80% 上限。",
            "关闭键盘背光", "快速关闭键盘背光，不清除已保存的颜色。", "锁定 Win 键", "游戏时禁用 Windows 键，防止误触弹出开始菜单。",
            "全局快捷键 (Ctrl+Alt+P)", "除 Nitro/Predator 键外，允许在任意键盘上使用 Ctrl+Alt+P 呼出 Nitro-Controller。", "开机音效", "在支持的机型上切换 Acer BIOS 开机动画和音效。",
            "活跃的独显进程", "风扇模式覆盖", "此游戏运行时可选的风扇行为覆盖（默认使用该模式已保存的风扇配置）。", "游戏运行时关闭键盘灯光，退出后恢复。", "默认");
        AddPhase3Shared(Hindi, "विंडो को पिन करें ताकि अन्य ऐप पर जाने पर यह स्वतः न छिपे।", "एक बार 100% चार्ज", "यात्रा के लिए अस्थायी रूप से 100% चार्ज करें, फिर फुल होने या अनप्लग करने पर स्वतः 80% सीमा पर लौटें।",
            "कीबोर्ड बैकलाइट बंद", "सहेजे गए रंग मिटाए बिना कीबोर्ड बैकलाइट तुरंत बंद करें।", "Win कुंजी लॉक", "गेमिंग के दौरान गलती से स्टार्ट मेन्यू खुलने से रोकने के लिए Windows कुंजी अक्षम करें।",
            "ग्लोबल शॉर्टकट (Ctrl+Alt+P)", "Nitro/Predator कुंजी के अलावा किसी भी कीबोर्ड से Ctrl+Alt+P द्वारा Nitro-Controller टॉगल करें।", "बूट साउंड", "समर्थित मॉडल पर Acer BIOS स्टार्टअप एनीमेशन और बूट साउंड टॉगल करें।",
            "सक्रिय dGPU प्रक्रियाएँ", "फैन मोड ओवरराइड", "यह गेम सक्रिय होने पर वैकल्पिक फैन व्यवहार ओवरराइड।", "यह गेम चलते समय कीबोर्ड लाइटिंग बंद करें और बंद होने पर पुनर्स्थापित करें।", "डिफ़ॉल्ट");
        AddPhase3Shared(Spanish, "Fija la ventana para que no se oculte automáticamente al cambiar de aplicación.", "Carga única al 100%", "Carga temporalmente al 100% para viajar y restaura automáticamente el límite del 80% al completarse o desconectarse.",
            "Apagar luz del teclado", "Apaga rápidamente la retroiluminación del teclado sin borrar tus colores guardados.", "Bloquear tecla Win", "Desactiva la tecla Windows mientras juegas para evitar abrir el menú Inicio por accidente.",
            "Atajo global (Ctrl+Alt+P)", "Permite abrir o cerrar Nitro-Controller desde cualquier teclado con Ctrl+Alt+P además de la tecla Nitro/Predator.", "Sonido de arranque", "Activa o desactiva la animación y el sonido de arranque de la BIOS Acer en modelos compatibles.",
            "Procesos activos en dGPU", "Anulación de modo de ventilador", "Anulación opcional del comportamiento del ventilador mientras este juego está activo.", "Apaga la iluminación del teclado mientras se ejecuta este juego y la restaura al salir.", "Predeterminado");
        AddPhase3Shared(French, "Épingle la fenêtre pour qu'elle ne se masque pas automatiquement lors d'un changement d'application.", "Charge unique à 100%", "Charge temporairement à 100% pour voyager, puis rétablit automatiquement la limite de 80% une fois plein ou débranché.",
            "Éteindre le rétroéclairage", "Éteint rapidement le rétroéclairage du clavier sans effacer vos couleurs enregistrées.", "Verrouiller la touche Win", "Désactive la touche Windows en jeu pour éviter d'ouvrir le menu Démarrer par erreur.",
            "Raccourci global (Ctrl+Alt+P)", "Permet d'afficher/masquer Nitro-Controller depuis n'importe quel clavier avec Ctrl+Alt+P en plus de la touche Nitro/Predator.", "Son de démarrage", "Active ou désactive l'animation et le son de démarrage du BIOS Acer sur les modèles pris en charge.",
            "Processus dGPU actifs", "Mode ventilateur forcé", "Remplacement optionnel du comportement des ventilateurs pendant l'exécution de ce jeu.", "Éteint l'éclairage du clavier pendant l'exécution de ce jeu et le restaure à la fermeture.", "Par défaut");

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

    private static void AddPhase3Shared(
        Dictionary<string, string> t,
        string pinTip, string oneTimeTitle, string oneTimeTip,
        string kbdOffTitle, string kbdOffTip, string winLockTitle, string winLockTip,
        string hotkeyTitle, string hotkeyTip, string bootSoundTitle, string bootSoundTip,
        string activeGpuTitle, string fanOverrideTitle, string fanOverrideTip, string gameKbdOffTip, string defaultLabel)
    {
        t["Pin window open so it does not auto-hide when focus moves to another app."] = pinTip;
        t["One-Time 100% Charge"] = oneTimeTitle;
        t["Temporarily charge to 100% once for travel, then automatically restore the 80% limit when full or unplugged."] = oneTimeTip;
        t["Keyboard Backlight Off"] = kbdOffTitle;
        t["Quickly turn keyboard backlight completely off without erasing your saved colors."] = kbdOffTip;
        t["Win Key Lock"] = winLockTitle;
        t["Disable the Windows key while gaming to prevent accidental Start menu popups."] = winLockTip;
        t["Global Hotkey (Ctrl+Alt+P)"] = hotkeyTitle;
        t["Allow toggling Nitro-Controller from any keyboard using Ctrl+Alt+P in addition to the Nitro/Predator key."] = hotkeyTip;
        t["Boot Sound"] = bootSoundTitle;
        t["Toggle Acer BIOS startup animation and boot sound on supported models."] = bootSoundTip;
        t["Active dGPU Processes"] = activeGpuTitle;
        t["Fan Mode Override"] = fanOverrideTitle;
        t["Optional fan behavior override while this game is active (Default uses the mode's saved fan profile)."] = fanOverrideTip;
        t["Turn off keyboard lighting while this game is running and restore it on exit."] = gameKbdOffTip;
        t["Default"] = defaultLabel;
    }
}
