using System.Runtime.CompilerServices;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    [ModuleInitializer]
    internal static void RegisterFanCalibrationTranslations()
    {
        AddAll("Calibration aborted for thermal safety: the CPU temperature cannot be read.",
            tr: "Kalibrasyon ısı güvenliği için durduruldu: CPU sıcaklığı okunamıyor.",
            zh: "出于散热安全已中止校准：无法读取 CPU 温度。",
            hi: "तापीय सुरक्षा के लिए कैलिब्रेशन रोका गया: CPU तापमान पढ़ा नहीं जा सकता।",
            es: "Calibración interrumpida por seguridad térmica: no se puede leer la temperatura de la CPU.",
            fr: "Calibration interrompue par sécurité thermique : la température du CPU est illisible.");
        AddAll("Calibration failed: unable to set Auto fan mode during idle probe ({0}).",
            tr: "Kalibrasyon başarısız: boşta ölçümü sırasında Otomatik fan modu ayarlanamadı ({0}).",
            zh: "校准失败：空闲检测期间无法设置自动风扇模式（{0}）。",
            hi: "कैलिब्रेशन विफल: निष्क्रिय जाँच के दौरान ऑटो फैन मोड सेट नहीं हो सका ({0})।",
            es: "Error de calibración: no se pudo activar el modo automático durante la prueba en reposo ({0}).",
            fr: "Échec de la calibration : impossible d'activer le mode Auto pendant le test au repos ({0}).");
        AddAll("Verifying Compal Direct-EC PWM capability...",
            tr: "Compal Direct-EC PWM desteği doğrulanıyor...",
            zh: "正在验证 Compal Direct-EC PWM 支持...",
            hi: "Compal Direct-EC PWM समर्थन की जाँच हो रही है...",
            es: "Verificando la compatibilidad con Compal Direct-EC PWM...",
            fr: "Vérification de la prise en charge de Compal Direct-EC PWM...");
        AddAll("Direct-EC not verified on this firmware; continuing with standard WMI calibration...",
            tr: "Direct-EC bu yazılımda doğrulanamadı; standart WMI kalibrasyonuyla devam ediliyor...",
            zh: "此固件上未通过 Direct-EC 验证；将继续标准 WMI 校准...",
            hi: "इस फ़र्मवेयर पर Direct-EC सत्यापित नहीं हुआ; मानक WMI कैलिब्रेशन जारी है...",
            es: "Direct-EC no verificado en este firmware; se continúa con la calibración WMI estándar...",
            fr: "Direct-EC non vérifié sur ce micrologiciel ; poursuite avec la calibration WMI standard...");
        AddAll("Stage 1/3: Read-only EC verification ({0})...",
            tr: "Aşama 1/3: Salt okunur EC doğrulaması ({0})...",
            zh: "阶段 1/3：只读 EC 验证（{0}）...",
            hi: "चरण 1/3: केवल-पठन EC सत्यापन ({0})...",
            es: "Fase 1/3: verificación del EC de solo lectura ({0})...",
            fr: "Étape 1/3 : vérification de l'EC en lecture seule ({0})...");
        AddAll("Stage 2/3: Testing gentle Direct-EC level {0}...",
            tr: "Aşama 2/3: Düşük Direct-EC kademesi {0} deneniyor...",
            zh: "阶段 2/3：正在测试低速 Direct-EC 档位 {0}...",
            hi: "चरण 2/3: हल्के Direct-EC स्तर {0} का परीक्षण...",
            es: "Fase 2/3: probando el nivel suave de Direct-EC {0}...",
            fr: "Étape 2/3 : test du niveau Direct-EC doux {0}...");
        AddAll("Stage 2/3: Verifying 0 RPM silent stop ({0})...",
            tr: "Aşama 2/3: 0 RPM sessiz duruş doğrulanıyor ({0})...",
            zh: "阶段 2/3：正在验证 0 RPM 静音停转（{0}）...",
            hi: "चरण 2/3: 0 RPM मौन रुकाव की जाँच ({0})...",
            es: "Fase 2/3: verificando la parada silenciosa a 0 RPM ({0})...",
            fr: "Étape 2/3 : vérification de l'arrêt silencieux à 0 tr/min ({0})...");
        AddAll("Stage 3/3: Restoring EC Auto and verifying readback...",
            tr: "Aşama 3/3: EC Otomatik geri yükleniyor ve doğrulanıyor...",
            zh: "阶段 3/3：正在恢复 EC 自动模式并验证回读...",
            hi: "चरण 3/3: EC ऑटो बहाल करके जाँच हो रही है...",
            es: "Fase 3/3: restaurando EC Auto y verificando la lectura...",
            fr: "Étape 3/3 : rétablissement d'EC Auto et vérification...");
    }
}
