using System.Runtime.CompilerServices;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    [ModuleInitializer]
    internal static void RegisterModeKeyActionTranslations()
    {
        AddAll("Toggle Max Fans", tr: "Fan Maksimum Aç / Kapat", zh: "开关风扇全速", hi: "अधिकतम फ़ैन चालू / बंद", es: "Ventiladores al máximo sí/no", fr: "Basculer ventilateurs max");
        AddAll("Mute Microphone", tr: "Mikrofonu Sustur", zh: "麦克风静音", hi: "माइक्रोफ़ोन म्यूट करें", es: "Silenciar micrófono", fr: "Couper le micro");
        AddAll("Toggle Overlay", tr: "Göstergeyi Aç / Kapat", zh: "开关悬浮监控", hi: "ओवरले चालू / बंद", es: "Mostrar/ocultar overlay", fr: "Basculer l’overlay");
        AddAll("Keyboard Light", tr: "Klavye Işığı", zh: "键盘背光", hi: "कीबोर्ड लाइट", es: "Luz del teclado", fr: "Éclairage du clavier");
        AddAll("Show / Hide App", tr: "Uygulamayı Göster / Gizle", zh: "显示 / 隐藏应用", hi: "ऐप दिखाएँ / छिपाएँ", es: "Mostrar/ocultar app", fr: "Afficher / masquer l’app");
        AddAll("Open Program", tr: "Program Aç", zh: "打开程序", hi: "प्रोग्राम खोलें", es: "Abrir programa", fr: "Ouvrir un programme");
        AddAll("Do Nothing", tr: "Hiçbir Şey Yapma", zh: "无操作", hi: "कुछ न करें", es: "No hacer nada", fr: "Ne rien faire");
        AddAll("Program to Open", tr: "Açılacak Program", zh: "要打开的程序", hi: "खोलने वाला प्रोग्राम", es: "Programa que se abrirá", fr: "Programme à ouvrir");
        AddAll("Choose", tr: "Seç", zh: "选择", hi: "चुनें", es: "Elegir", fr: "Choisir");
        AddAll("Select a program", tr: "Bir program seçin", zh: "选择程序", hi: "प्रोग्राम चुनें", es: "Selecciona un programa", fr: "Sélectionner un programme");
        AddAll("No program selected.", tr: "Program seçilmedi.", zh: "未选择程序。", hi: "कोई प्रोग्राम नहीं चुना गया।", es: "Ningún programa seleccionado.", fr: "Aucun programme sélectionné.");
        AddAll("Choose what pressing the physical chassis Mode / Turbo button does.",
            tr: "Kasadaki Mod / Turbo tuşuna basınca ne olacağını seçin.",
            zh: "选择按下机身 Mode / Turbo 键时执行的操作。",
            hi: "चुनें कि चेसिस का मोड / टर्बो बटन दबाने पर क्या हो।",
            es: "Elige qué hace el botón físico Mode / Turbo.",
            fr: "Choisissez l’action du bouton physique Mode / Turbo.");
        AddAll("Program opened by the Mode button. It starts with normal user rights, not as administrator.",
            tr: "Mod tuşunun açtığı program. Yönetici olarak değil, normal kullanıcı yetkisiyle başlar.",
            zh: "Mode 键打开的程序。以普通用户权限启动，而非管理员权限。",
            hi: "मोड बटन से खुलने वाला प्रोग्राम। यह व्यवस्थापक नहीं, सामान्य उपयोगकर्ता अधिकारों से शुरू होता है।",
            es: "Programa que abre el botón Mode. Se inicia con permisos normales, no como administrador.",
            fr: "Programme ouvert par le bouton Mode. Il démarre avec des droits normaux, pas en administrateur.");
        AddAll("Fans set to maximum.", tr: "Fanlar maksimuma alındı.", zh: "风扇已设为全速。", hi: "फ़ैन अधिकतम पर सेट किए गए।", es: "Ventiladores al máximo.", fr: "Ventilateurs au maximum.");
        AddAll("Fans returned to the previous setting.", tr: "Fanlar önceki ayara döndü.", zh: "风扇已恢复之前的设置。", hi: "फ़ैन पिछली सेटिंग पर लौट आए।", es: "Los ventiladores volvieron al ajuste anterior.", fr: "Ventilateurs revenus au réglage précédent.");
        AddAll("Fan mode could not be changed.", tr: "Fan modu değiştirilemedi.", zh: "无法更改风扇模式。", hi: "फ़ैन मोड नहीं बदला जा सका।", es: "No se pudo cambiar el modo del ventilador.", fr: "Impossible de changer le mode des ventilateurs.");
        AddAll("Microphone could not be changed.", tr: "Mikrofon değiştirilemedi.", zh: "无法更改麦克风状态。", hi: "माइक्रोफ़ोन नहीं बदला जा सका।", es: "No se pudo cambiar el micrófono.", fr: "Impossible de modifier le micro.");
        AddAll("Choose a program for the Mode button in Settings.", tr: "Ayarlar'dan Mod tuşu için bir program seçin.", zh: "请在设置中为 Mode 键选择程序。", hi: "सेटिंग्स में मोड बटन के लिए प्रोग्राम चुनें।", es: "Elige un programa para el botón Mode en Ajustes.", fr: "Choisissez un programme pour le bouton Mode dans les paramètres.");
        AddAll("The Mode button program could not be opened.", tr: "Mod tuşunun programı açılamadı.", zh: "无法打开 Mode 键对应的程序。", hi: "मोड बटन का प्रोग्राम नहीं खोला जा सका।", es: "No se pudo abrir el programa del botón Mode.", fr: "Impossible d’ouvrir le programme du bouton Mode.");
    }
}
