using System.Runtime.CompilerServices;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    [ModuleInitializer]
    internal static void RegisterFeatureSupportTranslations()
    {
        AddAll("This laptop does not support this feature.",
            tr: "Bu laptop bu özelliği desteklemiyor.",
            zh: "此笔记本电脑不支持该功能。",
            hi: "यह लैपटॉप इस सुविधा का समर्थन नहीं करता।",
            es: "Este portátil no admite esta función.",
            fr: "Cet ordinateur portable ne prend pas en charge cette fonction.");
        AddAll("Not available in dGPU Only mode. Switch to Auto first; the laptop will restart.",
            tr: "Yalnızca dGPU modunda kullanılamaz. Önce Otomatik'e geçin; laptop yeniden başlar.",
            zh: "仅独显模式下不可用。请先切换到自动；笔记本电脑将重新启动。",
            hi: "केवल dGPU मोड में उपलब्ध नहीं है। पहले स्वतः पर जाएँ; लैपटॉप पुनः प्रारंभ होगा।",
            es: "No disponible en el modo Solo dGPU. Cambie primero a Auto; el portátil se reiniciará.",
            fr: "Indisponible en mode dGPU seul. Passez d’abord en Auto ; l’ordinateur redémarrera.");
        AddAll("This laptop does not have NVIDIA Advanced Optimus. Use Auto, iGPU Only, or dGPU Only.",
            tr: "Bu laptopta NVIDIA Advanced Optimus yok. Otomatik, Yalnızca iGPU veya Yalnızca dGPU modunu kullanın.",
            zh: "此笔记本电脑没有 NVIDIA Advanced Optimus。请使用自动、仅核显或仅独显模式。",
            hi: "इस लैपटॉप में NVIDIA Advanced Optimus नहीं है। स्वतः, केवल iGPU या केवल dGPU का उपयोग करें।",
            es: "Este portátil no tiene NVIDIA Advanced Optimus. Use Auto, Solo iGPU o Solo dGPU.",
            fr: "Cet ordinateur n’a pas NVIDIA Advanced Optimus. Utilisez Auto, iGPU seul ou dGPU seul.");
        AddAll("The NVIDIA driver has not confirmed Advanced Optimus on this laptop yet. The app checks again when the NVIDIA GPU is in use.",
            tr: "NVIDIA sürücüsü bu laptopta Advanced Optimus olduğunu henüz doğrulamadı. Uygulama, NVIDIA GPU kullanılırken yeniden kontrol eder.",
            zh: "NVIDIA 驱动尚未确认此笔记本电脑支持 Advanced Optimus。使用 NVIDIA GPU 时，应用会再次检查。",
            hi: "NVIDIA ड्राइवर ने अभी तक इस लैपटॉप पर Advanced Optimus की पुष्टि नहीं की है। NVIDIA GPU के उपयोग में होने पर ऐप फिर से जाँच करेगा।",
            es: "El controlador de NVIDIA aún no ha confirmado Advanced Optimus en este portátil. La aplicación volverá a comprobarlo cuando se use la GPU NVIDIA.",
            fr: "Le pilote NVIDIA n’a pas encore confirmé Advanced Optimus sur cet ordinateur. L’application vérifiera de nouveau lorsque le GPU NVIDIA sera utilisé.");
        AddAll("Not available while Advanced Optimus is active. Switch to Auto first.",
            tr: "Advanced Optimus etkinken kullanılamaz. Önce Otomatik'e geçin.",
            zh: "Advanced Optimus 启用时不可用。请先切换到自动。",
            hi: "Advanced Optimus सक्रिय होने पर उपलब्ध नहीं है। पहले स्वतः पर जाएँ।",
            es: "No disponible mientras Advanced Optimus está activo. Cambie primero a Auto.",
            fr: "Indisponible lorsque Advanced Optimus est actif. Passez d’abord en Auto.");
        AddAll("Windows does not list an NVIDIA GPU on this laptop.",
            tr: "Windows bu laptopta bir NVIDIA GPU göstermiyor.",
            zh: "Windows 未在此笔记本电脑上列出 NVIDIA GPU。",
            hi: "Windows इस लैपटॉप पर कोई NVIDIA GPU नहीं दिखाता।",
            es: "Windows no muestra ninguna GPU NVIDIA en este portátil.",
            fr: "Windows ne répertorie aucun GPU NVIDIA sur cet ordinateur.");
        AddAll("This laptop's firmware does not offer a display switch (MUX) that the app can change.",
            tr: "Bu laptopun BIOS'unda uygulamanın değiştirebileceği bir ekran anahtarı (MUX) yok.",
            zh: "此笔记本电脑的固件没有提供应用可更改的显示切换开关 (MUX)。",
            hi: "इस लैपटॉप के फ़र्मवेयर में ऐसा डिस्प्ले स्विच (MUX) नहीं है जिसे ऐप बदल सके।",
            es: "El firmware de este portátil no ofrece un conmutador de pantalla (MUX) que la aplicación pueda cambiar.",
            fr: "Le micrologiciel de cet ordinateur ne propose pas de commutateur d’affichage (MUX) modifiable par l’application.");
        AddAll("Not available while the NVIDIA GPU is off. Switch to Auto first.",
            tr: "NVIDIA GPU kapalıyken kullanılamaz. Önce Otomatik'e geçin.",
            zh: "NVIDIA GPU 关闭时不可用。请先切换到自动。",
            hi: "NVIDIA GPU बंद होने पर उपलब्ध नहीं है। पहले स्वतः पर जाएँ।",
            es: "No disponible mientras la GPU NVIDIA está apagada. Cambie primero a Auto.",
            fr: "Indisponible lorsque le GPU NVIDIA est désactivé. Passez d’abord en Auto.");
        AddAll("The NVIDIA driver does not report a temperature limit that can be changed. It can only answer while the NVIDIA GPU is on.",
            tr: "NVIDIA sürücüsü değiştirilebilir bir sıcaklık sınırı bildirmiyor. Yalnızca NVIDIA GPU açıkken cevap verebilir.",
            zh: "NVIDIA 驱动没有报告可更改的温度限制。只有在 NVIDIA GPU 开启时它才能作答。",
            hi: "NVIDIA ड्राइवर बदली जा सकने वाली तापमान सीमा नहीं बताता। वह केवल NVIDIA GPU चालू होने पर ही उत्तर दे सकता है।",
            es: "El controlador de NVIDIA no indica un límite de temperatura modificable. Solo puede responder mientras la GPU NVIDIA está encendida.",
            fr: "Le pilote NVIDIA ne signale aucune limite de température modifiable. Il ne peut répondre que lorsque le GPU NVIDIA est allumé.");
    }
}
