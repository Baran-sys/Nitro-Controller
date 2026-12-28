using System.Runtime.CompilerServices;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    [ModuleInitializer]
    internal static void RegisterGHelperParityTranslations()
    {
        // Auto-Hibernate on Battery
        AddAll(
            "Auto-Hibernate on Battery",
            tr: "Pilde Otomatik Hazırda Beklet",
            zh: "电池睡眠自动休眠",
            hi: "बैटरी पर ऑटो-हाइबरनेट",
            es: "Hibernación automática en batería",
            fr: "Mise en veille prolongée auto sur batterie");

        AddAll(
            "Automatically hibernate after sleeping on battery for the selected duration to prevent Modern Standby battery drain and backpack overheating.",
            tr: "Modern Standby pil tüketimini ve çantada aşırı ısınmayı önlemek için pilde seçilen süre uyuduktan sonra otomatik olarak hazırda bekletir.",
            zh: "使用电池睡眠达到所选时长后自动进入休眠，防止现代待机耗电和背包内过热。",
            hi: "मॉडर्न स्टैंडबाय बैटरी ड्रेन और बैग में ओवरहीटिंग रोकने के लिए बैटरी पर चयनित अवधि तक सोने के बाद स्वतः हाइबरनेट करें।",
            es: "Hiberna automáticamente tras dormir con batería durante el tiempo seleccionado para evitar drenaje de Modern Standby y sobrecalentamiento.",
            fr: "Met automatiquement en veille prolongée après la durée choisie sur batterie pour éviter la décharge Modern Standby et la surchauffe.");

        // Global Mode Cycle (Ctrl+Shift+F5)
        AddAll(
            "Global Mode Cycle (Ctrl+Shift+F5)",
            tr: "Genel Mod Döngüsü (Ctrl+Shift+F5)",
            zh: "全局模式切换 (Ctrl+Shift+F5)",
            hi: "ग्लोबल मोड साइकिल (Ctrl+Shift+F5)",
            es: "Ciclo global de modo (Ctrl+Shift+F5)",
            fr: "Cycle global de mode (Ctrl+Shift+F5)");

        AddAll(
            "Cycle performance modes from any external keyboard using Ctrl+Shift+F5 (G-Helper style) with instant OSD toast.",
            tr: "Herhangi bir harici klavyeden Ctrl+Shift+F5 ile (G-Helper tarzı) anlık OSD bildirimiyle performans modları arasında geçiş yapın.",
            zh: "在任意外接键盘上使用 Ctrl+Shift+F5（G-Helper 风格）循环切换性能模式并显示即时提示。",
            hi: "तुरंत OSD टोस्ट के साथ किसी भी बाहरी कीबोर्ड से Ctrl+Shift+F5 (G-Helper शैली) द्वारा प्रदर्शन मोड बदलें।",
            es: "Cambia los modos de rendimiento desde cualquier teclado externo con Ctrl+Shift+F5 (estilo G-Helper) con aviso OSD instantáneo.",
            fr: "Faites défiler les modes de performance depuis tout clavier externe avec Ctrl+Shift+F5 (style G-Helper) et notification OSD.");

        // Battery Backlight Timeout
        AddAll(
            "Battery Backlight Timeout",
            tr: "Pilde Klavye Işığı Zaman Aşımı",
            zh: "电池键盘背光超时",
            hi: "बैटरी बैकलाइट टाइमआउट",
            es: "Tiempo de retroiluminación en batería",
            fr: "Délai du rétroéclairage sur batterie");

        AddAll(
            "Separate keyboard backlight idle timeout while running on battery (select Same as AC to inherit your main timeout).",
            tr: "Pilde çalışırken klavye ışığının boşta kalınca sönmesi için ayrı süre (ana süreyi kullanmak için AC ile Aynı seçin).",
            zh: "使用电池时的独立键盘背光空闲超时（选择“与电源相同”以继承主超时设置）。",
            hi: "बैटरी पर चलते समय अलग कीबोर्ड बैकलाइट निष्क्रिय टाइमआउट (मुख्य टाइमआउट के लिए AC जैसा ही चुनें)।",
            es: "Tiempo de inactividad independiente de la retroiluminación del teclado en batería (elige Igual que CA para heredar el principal).",
            fr: "Délai d'inactivité distinct du rétroéclairage clavier sur batterie (choisissez Comme sur secteur pour hériter du délai principal).");

        AddAll(
            "Same as AC",
            tr: "AC ile Aynı",
            zh: "与电源相同",
            hi: "AC जैसा ही",
            es: "Igual que CA",
            fr: "Comme sur secteur");

        // Per-Mode OS Power Mode Override
        AddAll(
            "OS Power Mode",
            tr: "Windows Güç Modu",
            zh: "系统电源模式",
            hi: "OS पावर मोड",
            es: "Modo de energía del SO",
            fr: "Mode d'alimentation système");

        AddAll(
            "Override the OS power overlay (Best Power Efficiency, Balanced, or Best Performance) paired with this performance mode.",
            tr: "Bu performans moduyla birlikte uygulanacak Windows güç modunu seçin (En İyi Güç Verimliliği, Dengeli veya En İyi Performans).",
            zh: "自定义与此性能模式配对的系统电源模式（最佳能效、平衡或最佳性能）。",
            hi: "इस प्रदर्शन मोड के साथ युग्मित OS पावर ओवरले (सर्वश्रेष्ठ पावर दक्षता, संतुलित या सर्वश्रेष्ठ प्रदर्शन) को ओवरराइड करें।",
            es: "Personaliza el modo de energía del SO (Mejor eficiencia, Equilibrado o Mejor rendimiento) vinculado a este perfil.",
            fr: "Personnalisez le mode d'alimentation système (Meilleure efficacité, Équilibré ou Meilleures performances) associé à ce profil.");

        AddAll(
            "Best Power Efficiency",
            tr: "En İyi Güç Verimliliği",
            zh: "最佳能效",
            hi: "सर्वश्रेष्ठ पावर दक्षता",
            es: "Mejor eficiencia energética",
            fr: "Meilleure efficacité énergétique");

        AddAll(
            "Best Performance",
            tr: "En İyi Performans",
            zh: "最佳性能",
            hi: "सर्वश्रेष्ठ प्रदर्शन",
            es: "Mejor rendimiento",
            fr: "Meilleures performances");

        // Fn-Key OSD Toasts (Touchpad, Microphone, Airplane Mode)
        AddAll(
            "Touchpad",
            tr: "Dokunmatik Yüzey",
            zh: "触控板",
            hi: "टचपैड",
            es: "Panel táctil",
            fr: "Pavé tactile");

        AddAll(
            "Microphone",
            tr: "Mikrofon",
            zh: "麦克风",
            hi: "माइक्रोफ़ोन",
            es: "Micrófono",
            fr: "Microphone");

        AddAll(
            "Muted",
            tr: "Sessize Alındı",
            zh: "已静音",
            hi: "म्यूट",
            es: "Silenciado",
            fr: "Muet");
    }

    private static void AddAll(string en, string tr, string zh, string hi, string es, string fr)
    {
        Turkish[en] = tr;
        Chinese[en] = zh;
        Hindi[en] = hi;
        Spanish[en] = es;
        French[en] = fr;
    }
}
