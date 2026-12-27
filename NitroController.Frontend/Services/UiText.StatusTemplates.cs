using System.Runtime.CompilerServices;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    // Templates for messages that carry a value. They apply once the message is built with
    // LocalizationService.Format(template, values) instead of an interpolated string.
    [ModuleInitializer]
    internal static void RegisterStatusTemplateTranslations()
    {
        AddAll("Run the ~11-second {0} Stage 1+2 safe verification?\n\n• Stage 1: Read-only WMI↔MMIO cross-check (0 writes)\n• Step 1: Gentle low speed ({1}/{2}, ~3.5 s)\n• Step 2: Silent stop (0/{2}, ~4.5 s if CPU < 65°C)\n• Step 3: Guaranteed automatic restore to EC Auto\n\nFans are never commanded to Max and thermal abort guards are active.",
            tr: "Yaklaşık 11 saniyelik {0} Aşama 1+2 güvenli doğrulaması çalıştırılsın mı?\n\n• Aşama 1: Salt okunur WMI↔MMIO karşılaştırması (0 yazma)\n• Adım 1: Hafif düşük hız ({1}/{2}, ~3,5 sn)\n• Adım 2: Sessiz duruş (0/{2}, CPU < 65°C ise ~4,5 sn)\n• Adım 3: EC Otomatik moduna garantili dönüş\n\nFanlar asla maksimum hıza çıkarılmaz ve aşırı ısınmada test durdurulur.",
            zh: "运行约 11 秒的 {0} 阶段 1+2 安全验证？\n\n• 阶段 1：只读 WMI↔MMIO 交叉核对（0 次写入）\n• 步骤 1：温和低速（{1}/{2}，约 3.5 秒）\n• 步骤 2：静音停转（0/{2}，CPU < 65°C 时约 4.5 秒）\n• 步骤 3：保证自动恢复为 EC 自动\n\n绝不会将风扇设为最大转速，并已启用过热中止保护。",
            hi: "लगभग 11 सेकंड का {0} चरण 1+2 सुरक्षित सत्यापन चलाएँ?\n\n• चरण 1: केवल-पढ़ने वाली WMI↔MMIO जाँच (0 राइट)\n• कदम 1: हल्की कम गति ({1}/{2}, ~3.5 से.)\n• कदम 2: शांत रुकाव (0/{2}, CPU < 65°C होने पर ~4.5 से.)\n• कदम 3: EC ऑटो पर निश्चित स्वचालित वापसी\n\nफैन को कभी अधिकतम गति नहीं दी जाती और अधिक तापमान पर परीक्षण रुक जाता है।",
            es: "¿Ejecutar la verificación segura {0} de etapas 1+2 (~11 segundos)?\n\n• Etapa 1: comprobación cruzada WMI↔MMIO de solo lectura (0 escrituras)\n• Paso 1: velocidad baja y suave ({1}/{2}, ~3,5 s)\n• Paso 2: parada silenciosa (0/{2}, ~4,5 s si CPU < 65 °C)\n• Paso 3: restauración automática garantizada a EC Auto\n\nLos ventiladores nunca se ponen al máximo y la protección térmica está activa.",
            fr: "Lancer la vérification sécurisée {0}, étapes 1+2 (~11 secondes) ?\n\n• Étape 1 : contrôle croisé WMI↔MMIO en lecture seule (0 écriture)\n• Phase 1 : vitesse basse et douce ({1}/{2}, ~3,5 s)\n• Phase 2 : arrêt silencieux (0/{2}, ~4,5 s si CPU < 65 °C)\n• Phase 3 : retour automatique garanti à EC Auto\n\nLes ventilateurs ne sont jamais poussés au maximum et l’arrêt thermique est actif.");
        AddAll("The following processes are currently using the dGPU:\n\n{0}\n\nSwitching to iGPU-only mode may interrupt or close GPU workloads. Do you still want to switch?",
            tr: "Şu süreçler dGPU'yu kullanıyor:\n\n{0}\n\nYalnızca iGPU moduna geçmek GPU kullanan işleri kesebilir veya kapatabilir. Yine de geçilsin mi?",
            zh: "以下进程正在使用独显：\n\n{0}\n\n切换到仅核显模式可能会中断或关闭 GPU 任务。仍要切换吗？",
            hi: "ये प्रक्रियाएँ अभी dGPU का उपयोग कर रही हैं:\n\n{0}\n\nकेवल iGPU मोड पर जाने से GPU कार्य रुक या बंद हो सकते हैं। फिर भी स्विच करें?",
            es: "Estos procesos están usando la dGPU:\n\n{0}\n\nCambiar a Solo iGPU puede interrumpir o cerrar tareas de la GPU. ¿Quieres cambiar de todos modos?",
            fr: "Ces processus utilisent actuellement le dGPU :\n\n{0}\n\nPasser en iGPU seul peut interrompre ou fermer des tâches GPU. Voulez-vous quand même basculer ?");
        AddAll("{0} and {1} more",
            tr: "{0} ve {1} tane daha",
            zh: "{0} 以及另外 {1} 个",
            hi: "{0} और {1} अन्य",
            es: "{0} y {1} más",
            fr: "{0} et {1} de plus");
        AddAll("Nitro-Controller could not start.\n\n{0}\n\nError log: {1}",
            tr: "Nitro-Controller başlatılamadı.\n\n{0}\n\nHata günlüğü: {1}",
            zh: "Nitro-Controller 无法启动。\n\n{0}\n\n错误日志：{1}",
            hi: "Nitro-Controller शुरू नहीं हो सका।\n\n{0}\n\nत्रुटि लॉग: {1}",
            es: "No se pudo iniciar Nitro-Controller.\n\n{0}\n\nRegistro de errores: {1}",
            fr: "Impossible de démarrer Nitro-Controller.\n\n{0}\n\nJournal d’erreurs : {1}");
        AddAll("Added {0} game(s) from Steam/Epic/GOG/Xbox.",
            tr: "Steam/Epic/GOG/Xbox üzerinden {0} oyun eklendi.",
            zh: "已从 Steam/Epic/GOG/Xbox 添加 {0} 个游戏。",
            hi: "Steam/Epic/GOG/Xbox से {0} गेम जोड़े गए।",
            es: "Se añadieron {0} juego(s) de Steam/Epic/GOG/Xbox.",
            fr: "{0} jeu(x) ajouté(s) depuis Steam/Epic/GOG/Xbox.");
        AddAll("Active on {0}",
            tr: "{0} üzerinde etkin",
            zh: "已在 {0} 上启用",
            hi: "{0} पर सक्रिय",
            es: "Activo en {0}",
            fr: "Actif sur {0}");
        AddAll("DTS endpoint ({0}) — Windows currently outputs to {1}",
            tr: "DTS çıkışı ({0}) — Windows şu anda sesi {1} aygıtına veriyor",
            zh: "DTS 端点（{0}）— Windows 当前输出到 {1}",
            hi: "DTS एंडपॉइंट ({0}) — Windows अभी {1} पर ध्वनि भेज रहा है",
            es: "Salida DTS ({0}) — Windows usa ahora {1}",
            fr: "Sortie DTS ({0}) — Windows utilise actuellement {1}");
        AddAll("another device",
            tr: "başka bir aygıt",
            zh: "其他设备",
            hi: "कोई दूसरा डिवाइस",
            es: "otro dispositivo",
            fr: "un autre périphérique");
        AddAll("Display rejected {0}Hz. Still at {1}Hz.",
            tr: "Ekran {0} Hz'i kabul etmedi. Hız {1} Hz olarak kaldı.",
            zh: "显示器拒绝了 {0}Hz，仍为 {1}Hz。",
            hi: "डिस्प्ले ने {0}Hz अस्वीकार किया। अभी भी {1}Hz पर है।",
            es: "La pantalla rechazó {0} Hz. Sigue en {1} Hz.",
            fr: "L’écran a refusé {0} Hz. Il reste à {1} Hz.");
        AddAll("{0}Hz was not confirmed. Still at {1}Hz.",
            tr: "{0} Hz doğrulanamadı. Hız {1} Hz olarak kaldı.",
            zh: "{0}Hz 未得到确认，仍为 {1}Hz。",
            hi: "{0}Hz की पुष्टि नहीं हुई। अभी भी {1}Hz पर है।",
            es: "No se confirmaron {0} Hz. Sigue en {1} Hz.",
            fr: "{0} Hz non confirmé. L’écran reste à {1} Hz.");
        AddAll("Display: {0}Hz",
            tr: "Ekran: {0} Hz",
            zh: "显示：{0}Hz",
            hi: "डिस्प्ले: {0}Hz",
            es: "Pantalla: {0} Hz",
            fr: "Écran : {0} Hz");
        AddAll("Could not change refresh rate: {0}",
            tr: "Yenileme hızı değiştirilemedi: {0}",
            zh: "无法更改刷新率：{0}",
            hi: "रिफ़्रेश रेट नहीं बदला जा सका: {0}",
            es: "No se pudo cambiar la frecuencia de actualización: {0}",
            fr: "Impossible de changer la fréquence de rafraîchissement : {0}");
        AddAll("Failed to stop conflicting services: {0}",
            tr: "Çakışan servisler durdurulamadı: {0}",
            zh: "无法停止冲突的服务：{0}",
            hi: "टकराने वाली सेवाएँ नहीं रोकी जा सकीं: {0}",
            es: "No se pudieron detener los servicios en conflicto: {0}",
            fr: "Impossible d’arrêter les services en conflit : {0}");
        AddAll("{0} fan settings saved.",
            tr: "{0} fan ayarları kaydedildi.",
            zh: "{0} 风扇设置已保存。",
            hi: "{0} फैन सेटिंग्स सहेजी गईं।",
            es: "Ajustes de ventiladores de {0} guardados.",
            fr: "Paramètres des ventilateurs {0} enregistrés.");
        AddAll("External EC sensor conflict detected ({0}, {1} ms).",
            tr: "Harici EC sensör çakışması algılandı ({0}, {1} ms).",
            zh: "检测到外部 EC 传感器冲突（{0}，{1} ms）。",
            hi: "बाहरी EC सेंसर टकराव मिला ({0}, {1} ms)।",
            es: "Conflicto externo con el sensor EC detectado ({0}, {1} ms).",
            fr: "Conflit externe de capteur EC détecté ({0}, {1} ms).");
        AddAll("Calibration failed: unable to set fan duty to {0}%.",
            tr: "Kalibrasyon başarısız: fan gücü %{0} olarak ayarlanamadı.",
            zh: "校准失败：无法将风扇占空比设为 {0}%。",
            hi: "कैलिब्रेशन विफल: फैन ड्यूटी {0}% पर सेट नहीं हो सकी।",
            es: "Calibración fallida: no se pudo fijar el ciclo PWM en {0}%.",
            fr: "Échec de la calibration : impossible de régler le cycle PWM à {0}%.");
        AddAll("Calibration failed: tachometer readback unavailable at {0}%.",
            tr: "Kalibrasyon başarısız: %{0} değerinde fan devri okunamadı.",
            zh: "校准失败：{0}% 时无法读取转速。",
            hi: "कैलिब्रेशन विफल: {0}% पर फैन गति नहीं पढ़ी जा सकी।",
            es: "Calibración fallida: no se pudieron leer las RPM al {0}%.",
            fr: "Échec de la calibration : lecture du régime impossible à {0}%.");
        AddAll("Calibration aborted for thermal safety (CPU {0}C, GPU {1}C).",
            tr: "Kalibrasyon ısı güvenliği için durduruldu (CPU {0}°C, GPU {1}°C).",
            zh: "出于过热保护已中止校准（CPU {0}°C，GPU {1}°C）。",
            hi: "तापमान सुरक्षा के लिए कैलिब्रेशन रोका गया (CPU {0}°C, GPU {1}°C)।",
            es: "Calibración cancelada por seguridad térmica (CPU {0} °C, GPU {1} °C).",
            fr: "Calibration interrompue par sécurité thermique (CPU {0} °C, GPU {1} °C).");
        AddAll("GPU mode already set to {0}.",
            tr: "GPU modu zaten {0}.",
            zh: "GPU 模式已是 {0}。",
            hi: "GPU मोड पहले से {0} है।",
            es: "El modo de GPU ya es {0}.",
            fr: "Le mode GPU est déjà {0}.");
        AddAll("GPU mode set to {0}.",
            tr: "GPU modu {0} olarak ayarlandı.",
            zh: "GPU 模式已设为 {0}。",
            hi: "GPU मोड {0} पर सेट किया गया।",
            es: "Modo de GPU establecido en {0}.",
            fr: "Mode GPU réglé sur {0}.");
        AddAll("Could not switch GPU mode: {0}",
            tr: "GPU modu değiştirilemedi: {0}",
            zh: "无法切换 GPU 模式：{0}",
            hi: "GPU मोड नहीं बदला जा सका: {0}",
            es: "No se pudo cambiar el modo de GPU: {0}",
            fr: "Impossible de changer le mode GPU : {0}");
        AddAll("GPU mode error: {0}",
            tr: "GPU modu hatası: {0}",
            zh: "GPU 模式错误：{0}",
            hi: "GPU मोड त्रुटि: {0}",
            es: "Error del modo de GPU: {0}",
            fr: "Erreur du mode GPU : {0}");
        AddAll("Could not restart the NVIDIA GPU: {0}",
            tr: "NVIDIA GPU yeniden başlatılamadı: {0}",
            zh: "无法重启 NVIDIA GPU：{0}",
            hi: "NVIDIA GPU रीस्टार्ट नहीं हो सका: {0}",
            es: "No se pudo reiniciar la GPU NVIDIA: {0}",
            fr: "Impossible de redémarrer le GPU NVIDIA : {0}");
        AddAll("dGPU restart failed: {0}",
            tr: "dGPU yeniden başlatılamadı: {0}",
            zh: "独显重启失败：{0}",
            hi: "dGPU रीस्टार्ट विफल: {0}",
            es: "Error al reiniciar la dGPU: {0}",
            fr: "Échec du redémarrage du dGPU : {0}");
        AddAll("Adapter restarted; automatic display mode failed: {0}",
            tr: "Bağdaştırıcı yeniden başlatıldı; otomatik ekran modu ayarlanamadı: {0}",
            zh: "适配器已重启；自动显示模式设置失败：{0}",
            hi: "एडाप्टर रीस्टार्ट हुआ; स्वचालित डिस्प्ले मोड विफल: {0}",
            es: "Adaptador reiniciado; falló el modo de pantalla automático: {0}",
            fr: "Carte redémarrée ; échec du mode d’affichage automatique : {0}");
        AddAll("{0} process(es) holding discrete GPU active",
            tr: "{0} süreç harici GPU'yu uyanık tutuyor",
            zh: "{0} 个进程正在占用独显",
            hi: "{0} प्रक्रिया(एँ) अलग GPU को सक्रिय रख रही हैं",
            es: "{0} proceso(s) mantienen activa la GPU dedicada",
            fr: "{0} processus maintiennent le GPU dédié actif");
        AddAll("Could not apply automatic tuning: {0}",
            tr: "Otomatik ince ayar uygulanamadı: {0}",
            zh: "无法应用自动调校：{0}",
            hi: "स्वचालित ट्यूनिंग लागू नहीं हो सकी: {0}",
            es: "No se pudo aplicar el ajuste automático: {0}",
            fr: "Impossible d’appliquer le réglage automatique : {0}");
        AddAll("Could not switch Acer mode: {0}",
            tr: "Acer modu değiştirilemedi: {0}",
            zh: "无法切换 Acer 模式：{0}",
            hi: "Acer मोड नहीं बदला जा सका: {0}",
            es: "No se pudo cambiar el modo Acer: {0}",
            fr: "Impossible de changer le mode Acer : {0}");
        AddAll("Turbo mode was reverted to {0} by EC firmware (requires AC power, sufficient battery/adapter capacity, and model support).",
            tr: "EC yazılımı Turbo modunu {0} moduna geri aldı (adaptör, yeterli pil/adaptör kapasitesi ve model desteği gerekir).",
            zh: "EC 固件已将极速模式恢复为 {0}（需要接通电源、足够的电池/适配器容量以及机型支持）。",
            hi: "EC फ़र्मवेयर ने टर्बो मोड को {0} पर लौटाया (AC पावर, पर्याप्त बैटरी/एडाप्टर क्षमता और मॉडल समर्थन आवश्यक)।",
            es: "El firmware EC revirtió el modo Turbo a {0} (requiere CA, capacidad suficiente de batería/adaptador y compatibilidad del modelo).",
            fr: "Le firmware EC a ramené le mode Turbo à {0} (secteur, capacité batterie/adaptateur suffisante et modèle compatible requis).");
        AddAll("{0} mode was reverted to {1} by EC firmware.",
            tr: "EC yazılımı {0} modunu {1} moduna geri aldı.",
            zh: "EC 固件已将 {0} 模式恢复为 {1}。",
            hi: "EC फ़र्मवेयर ने {0} मोड को {1} पर लौटाया।",
            es: "El firmware EC revirtió el modo {0} a {1}.",
            fr: "Le firmware EC a ramené le mode {0} à {1}.");
        AddAll("Hybrid drain mitigated: switched to {0} to reduce AC adapter load.",
            tr: "Hibrit güç açığı giderildi: adaptör yükünü azaltmak için {0} moduna geçildi.",
            zh: "已缓解混合供电耗电：已切换到 {0} 以降低适配器负载。",
            hi: "हाइब्रिड ड्रेन कम किया गया: AC एडाप्टर का भार घटाने के लिए {0} पर स्विच किया गया।",
            es: "Consumo híbrido mitigado: se cambió a {0} para reducir la carga del adaptador.",
            fr: "Décharge hybride atténuée : passage à {0} pour réduire la charge de l’adaptateur.");
        AddAll("Hybrid power drain detected on AC (-{0} W, battery at {1}). Consider lowering CPU PL1 or GPU wattage limit.",
            tr: "Adaptör takılıyken pilden güç çekiliyor (-{0} W, pil {1}). CPU PL1 veya GPU watt limitini düşürmeyi düşünün.",
            zh: "检测到接通电源时电池仍在放电（-{0} W，电池 {1}）。建议降低 CPU PL1 或 GPU 功耗限制。",
            hi: "AC लगे होने पर भी बैटरी खर्च हो रही है (-{0} W, बैटरी {1})। CPU PL1 या GPU वॉट सीमा घटाने पर विचार करें।",
            es: "La batería se descarga con la CA conectada (-{0} W, batería al {1}). Considera reducir el PL1 de CPU o el límite de vatios de GPU.",
            fr: "La batterie se décharge sur secteur (-{0} W, batterie à {1}). Envisagez de réduire le PL1 du CPU ou la limite en watts du GPU.");
        AddAll("Battery calibration error: {0}",
            tr: "Pil kalibrasyonu hatası: {0}",
            zh: "电池校准错误：{0}",
            hi: "बैटरी कैलिब्रेशन त्रुटि: {0}",
            es: "Error de calibración de batería: {0}",
            fr: "Erreur de calibration de la batterie : {0}");
        AddAll("Battery limit update failed: {0}",
            tr: "Pil sınırı güncellenemedi: {0}",
            zh: "电池限制更新失败：{0}",
            hi: "बैटरी सीमा अपडेट विफल: {0}",
            es: "Error al actualizar el límite de batería: {0}",
            fr: "Échec de la mise à jour de la limite de batterie : {0}");
        AddAll("Battery Care Limit: {0}% (Preserving Health)",
            tr: "Pil Koruma Sınırı: %{0} (Pil Sağlığı Korunuyor)",
            zh: "电池养护上限：{0}%（保护健康度）",
            hi: "बैटरी केयर सीमा: {0}% (स्वास्थ्य सुरक्षित)",
            es: "Límite de cuidado de batería: {0}% (preserva su salud)",
            fr: "Limite de protection de la batterie : {0}% (préserve sa santé)");
        AddAll("Health: {0}% ({1}){2}",
            tr: "Sağlık: %{0} ({1}){2}",
            zh: "健康度：{0}%（{1}）{2}",
            hi: "स्वास्थ्य: {0}% ({1}){2}",
            es: "Estado: {0}% ({1}){2}",
            fr: "État : {0}% ({1}){2}");
        AddAll("{0} cycles",
            tr: "{0} döngü",
            zh: "{0} 次循环",
            hi: "{0} चक्र",
            es: "{0} ciclos",
            fr: "{0} cycles");
        AddAll("ETA ~{0}h {1}m",
            tr: "Kalan ~{0} sa {1} dk",
            zh: "预计剩余约 {0} 小时 {1} 分",
            hi: "शेष ~{0} घं. {1} मि.",
            es: "Restan ~{0} h {1} min",
            fr: "Reste ~{0} h {1} min");
        AddAll("Export failed: {0}",
            tr: "Dışa aktarma başarısız: {0}",
            zh: "导出失败：{0}",
            hi: "निर्यात विफल: {0}",
            es: "Error al exportar: {0}",
            fr: "Échec de l’exportation : {0}");
        AddAll("Import failed: {0}",
            tr: "İçe aktarma başarısız: {0}",
            zh: "导入失败：{0}",
            hi: "आयात विफल: {0}",
            es: "Error al importar: {0}",
            fr: "Échec de l’importation : {0}");
        AddAll("Diagnostic export failed: {0}",
            tr: "Tanılama dışa aktarılamadı: {0}",
            zh: "诊断导出失败：{0}",
            hi: "डायग्नोस्टिक निर्यात विफल: {0}",
            es: "Error al exportar el diagnóstico: {0}",
            fr: "Échec de l’exportation du diagnostic : {0}");
        AddAll("Diagnostic bundle saved ({0} files).",
            tr: "Tanılama paketi kaydedildi ({0} dosya).",
            zh: "诊断包已保存（{0} 个文件）。",
            hi: "डायग्नोस्टिक बंडल सहेजा गया ({0} फ़ाइलें)।",
            es: "Paquete de diagnóstico guardado ({0} archivos).",
            fr: "Pack de diagnostic enregistré ({0} fichiers).");
        AddAll("Error: {0}",
            tr: "Hata: {0}",
            zh: "错误：{0}",
            hi: "त्रुटि: {0}",
            es: "Error: {0}",
            fr: "Erreur : {0}");
        AddAll("Startup config failed: {0}",
            tr: "Başlangıç ayarı yapılamadı: {0}",
            zh: "启动项配置失败：{0}",
            hi: "स्टार्टअप कॉन्फ़िगरेशन विफल: {0}",
            es: "Error al configurar el inicio: {0}",
            fr: "Échec de la configuration du démarrage : {0}");
        AddAll("Boot sound update failed: {0}",
            tr: "Açılış sesi güncellenemedi: {0}",
            zh: "开机音效更新失败：{0}",
            hi: "बूट साउंड अपडेट विफल: {0}",
            es: "Error al actualizar el sonido de arranque: {0}",
            fr: "Échec de la mise à jour du son de démarrage : {0}");
        AddAll("Some settings could not be restored: {0}",
            tr: "Bazı ayarlar geri yüklenemedi: {0}",
            zh: "部分设置无法恢复：{0}",
            hi: "कुछ सेटिंग्स बहाल नहीं हो सकीं: {0}",
            es: "No se pudieron restaurar algunos ajustes: {0}",
            fr: "Certains paramètres n’ont pas pu être restaurés : {0}");
        AddAll("Could not restore settings: {0}",
            tr: "Ayarlar geri yüklenemedi: {0}",
            zh: "无法恢复设置：{0}",
            hi: "सेटिंग्स बहाल नहीं हो सकीं: {0}",
            es: "No se pudieron restaurar los ajustes: {0}",
            fr: "Impossible de restaurer les paramètres : {0}");
        AddAll("Blur Style: {0}",
            tr: "Bulanıklık Tipi: {0}",
            zh: "模糊样式：{0}",
            hi: "ब्लर शैली: {0}",
            es: "Estilo de desenfoque: {0}",
            fr: "Style de flou : {0}");
        AddAll("Could not save tuning setting: {0}",
            tr: "İnce ayar kaydedilemedi: {0}",
            zh: "无法保存调校设置：{0}",
            hi: "ट्यूनिंग सेटिंग सहेजी नहीं जा सकी: {0}",
            es: "No se pudo guardar el ajuste: {0}",
            fr: "Impossible d’enregistrer le réglage : {0}");
        AddAll("Could not apply: {0}",
            tr: "Uygulanamadı: {0}",
            zh: "无法应用：{0}",
            hi: "लागू नहीं हो सका: {0}",
            es: "No se pudo aplicar: {0}",
            fr: "Impossible d’appliquer : {0}");
        AddAll("Could not capture factory defaults: {0}",
            tr: "Fabrika değerleri kaydedilemedi: {0}",
            zh: "无法获取出厂默认值：{0}",
            hi: "फ़ैक्टरी डिफ़ॉल्ट कैप्चर नहीं हो सके: {0}",
            es: "No se pudieron capturar los valores de fábrica: {0}",
            fr: "Impossible de capturer les valeurs d’usine : {0}");
        AddAll("Tuning stays off: {0}",
            tr: "İnce ayar kapalı kalıyor: {0}",
            zh: "调校保持关闭：{0}",
            hi: "ट्यूनिंग बंद रहेगी: {0}",
            es: "El ajuste sigue desactivado: {0}",
            fr: "Le réglage reste désactivé : {0}");
        AddAll("USB power-off charging: N/A. {0}",
            tr: "Kapalıyken USB şarjı kullanılamıyor. {0}",
            zh: "USB 关机充电：不可用。{0}",
            hi: "पावर-ऑफ़ USB चार्जिंग: उपलब्ध नहीं। {0}",
            es: "Carga USB con el equipo apagado: no disponible. {0}",
            fr: "Charge USB à l’arrêt : indisponible. {0}");
        AddAll("Direct-EC self-test unavailable: {0}",
            tr: "Direct-EC testi kullanılamıyor: {0}",
            zh: "直连 EC 自检不可用：{0}",
            hi: "Direct-EC सेल्फ़-टेस्ट उपलब्ध नहीं: {0}",
            es: "Autoprueba de Direct-EC no disponible: {0}",
            fr: "Autotest Direct-EC indisponible : {0}");
        AddAll("Direct-EC test error (Auto restored): {0}",
            tr: "Direct-EC test hatası (Otomatik geri yüklendi): {0}",
            zh: "直连 EC 测试错误（已恢复自动）：{0}",
            hi: "Direct-EC टेस्ट त्रुटि (ऑटो बहाल): {0}",
            es: "Error en la prueba Direct-EC (Auto restaurado): {0}",
            fr: "Erreur du test Direct-EC (Auto rétabli) : {0}");
        AddAll("Conflicting Acer services running: {0} (may contend for EC/ModeKey/RGB)",
            tr: "Çakışan Acer servisleri çalışıyor: {0} (EC, Mod tuşu veya RGB kontrolünde çakışabilir)",
            zh: "冲突的 Acer 服务正在运行：{0}（可能争用 EC/模式键/RGB）",
            hi: "टकराने वाली Acer सेवाएँ चल रही हैं: {0} (EC/मोड कुंजी/RGB में टकराव हो सकता है)",
            es: "Servicios de Acer en conflicto en ejecución: {0} (pueden interferir con EC/tecla Mode/RGB)",
            fr: "Services Acer en conflit actifs : {0} (peuvent interférer avec EC/touche Mode/RGB)");
    }
}
