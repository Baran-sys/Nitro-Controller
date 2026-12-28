using System.Runtime.CompilerServices;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    [ModuleInitializer]
    internal static void RegisterAutomationTranslations()
    {
        AddAll("Plugged in",
            tr: "Prize takılıyken",
            zh: "接通电源时",
            hi: "चार्जर लगा होने पर",
            es: "Conectado a la corriente",
            fr: "Branché sur secteur");
        AddAll("On battery",
            tr: "Pildeyken",
            zh: "使用电池时",
            hi: "बैटरी पर",
            es: "Con batería",
            fr: "Sur batterie");
        AddAll("External display connected",
            tr: "Harici ekran bağlıyken",
            zh: "连接外接显示器时",
            hi: "बाहरी डिस्प्ले जुड़ा होने पर",
            es: "Pantalla externa conectada",
            fr: "Écran externe connecté");
        AddAll("Time of day",
            tr: "Günün saati",
            zh: "时间段",
            hi: "दिन का समय",
            es: "Hora del día",
            fr: "Heure de la journée");
        AddAll("App running",
            tr: "Uygulama çalışırken",
            zh: "应用运行时",
            hi: "ऐप चलने पर",
            es: "Aplicación en ejecución",
            fr: "Application en cours");
        AddAll("Keyboard light",
            tr: "Klavye ışığı",
            zh: "键盘灯",
            hi: "कीबोर्ड लाइट",
            es: "Luz del teclado",
            fr: "Éclairage du clavier");
        AddAll("Keyboard brightness",
            tr: "Klavye parlaklığı",
            zh: "键盘亮度",
            hi: "कीबोर्ड की चमक",
            es: "Brillo del teclado",
            fr: "Luminosité du clavier");
        AddAll("Turn off the NVIDIA GPU",
            tr: "NVIDIA GPU'yu kapat",
            zh: "关闭 NVIDIA GPU",
            hi: "NVIDIA GPU बंद करें",
            es: "Apagar la GPU NVIDIA",
            fr: "Éteindre le GPU NVIDIA");
        AddAll("This rule is already in the list.",
            tr: "Bu kural zaten listede.",
            zh: "此规则已在列表中。",
            hi: "यह नियम पहले से सूची में है।",
            es: "Esta regla ya está en la lista.",
            fr: "Cette règle est déjà dans la liste.");
        AddAll("Enter two different times, such as 22:00 and 07:00.",
            tr: "İki farklı saat gir, örneğin 22:00 ve 07:00.",
            zh: "请输入两个不同的时间，例如 22:00 和 07:00。",
            hi: "दो अलग समय लिखें, जैसे 22:00 और 07:00।",
            es: "Escribe dos horas distintas, como 22:00 y 07:00.",
            fr: "Saisissez deux heures différentes, comme 22:00 et 07:00.");
        AddAll("Enter the app's file name, such as game.exe.",
            tr: "Uygulamanın dosya adını gir, örneğin game.exe.",
            zh: "请输入应用的文件名，例如 game.exe。",
            hi: "ऐप की फ़ाइल का नाम लिखें, जैसे game.exe।",
            es: "Escribe el nombre del archivo de la aplicación, como game.exe.",
            fr: "Saisissez le nom de fichier de l'application, comme game.exe.");
        AddAll("The rule could not be saved. The settings file cannot be written.",
            tr: "Kural kaydedilemedi. Ayar dosyasına yazılamıyor.",
            zh: "无法保存规则。设置文件无法写入。",
            hi: "नियम सहेजा नहीं जा सका। सेटिंग्स फ़ाइल में लिखा नहीं जा सकता।",
            es: "No se pudo guardar la regla. No se puede escribir el archivo de ajustes.",
            fr: "La règle n'a pas pu être enregistrée. Le fichier de paramètres n'est pas accessible en écriture.");
        AddAll("A rule runs once, each time its condition starts.",
            tr: "Bir kural, koşulu her başladığında bir kez çalışır.",
            zh: "每次条件开始满足时，规则运行一次。",
            hi: "हर बार शर्त शुरू होने पर नियम एक बार चलता है।",
            es: "Una regla se ejecuta una vez cada vez que empieza su condición.",
            fr: "Une règle s'exécute une fois, à chaque début de sa condition.");
        AddAll("No rules yet.",
            tr: "Henüz kural yok.",
            zh: "还没有规则。",
            hi: "अभी कोई नियम नहीं है।",
            es: "Aún no hay reglas.",
            fr: "Aucune règle pour l'instant.");
        AddAll("When",
            tr: "Ne zaman",
            zh: "当",
            hi: "कब",
            es: "Cuándo",
            fr: "Quand");
        AddAll("Change",
            tr: "Değiştir",
            zh: "更改",
            hi: "बदलें",
            es: "Cambiar",
            fr: "Modifier");
        AddAll("To",
            tr: "Yeni değer",
            zh: "改为",
            hi: "नया मान",
            es: "A",
            fr: "En");
        AddAll("Start and end time",
            tr: "Başlangıç ve bitiş saati",
            zh: "开始和结束时间",
            hi: "शुरू और समाप्ति का समय",
            es: "Hora de inicio y fin",
            fr: "Heure de début et de fin");
        AddAll("Start time",
            tr: "Başlangıç saati",
            zh: "开始时间",
            hi: "शुरू का समय",
            es: "Hora de inicio",
            fr: "Heure de début");
        AddAll("End time",
            tr: "Bitiş saati",
            zh: "结束时间",
            hi: "समाप्ति का समय",
            es: "Hora de fin",
            fr: "Heure de fin");
        AddAll("App file name",
            tr: "Uygulama dosya adı",
            zh: "应用文件名",
            hi: "ऐप फ़ाइल का नाम",
            es: "Nombre del archivo de la aplicación",
            fr: "Nom de fichier de l'application");
        AddAll("Add Rule",
            tr: "Kural Ekle",
            zh: "添加规则",
            hi: "नियम जोड़ें",
            es: "Añadir regla",
            fr: "Ajouter une règle");
        AddAll("Create, switch off, or remove automation rules.",
            tr: "Otomasyon kuralı oluştur, kapat veya kaldır.",
            zh: "创建、关闭或删除自动化规则。",
            hi: "ऑटोमेशन नियम बनाएं, बंद करें या हटाएं।",
            es: "Crear, desactivar o quitar reglas de automatización.",
            fr: "Créer, désactiver ou supprimer des règles d'automatisation.");
        AddAll("Edit Rules",
            tr: "Kuralları Düzenle",
            zh: "编辑规则",
            hi: "नियम संपादित करें",
            es: "Editar reglas",
            fr: "Modifier les règles");
    }
}
