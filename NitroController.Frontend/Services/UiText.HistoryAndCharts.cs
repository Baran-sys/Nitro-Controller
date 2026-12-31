namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    internal const string SessionsCountEn = "{0} sessions";
    internal const string ExportedCsvEn = "Exported to {0}";

    private static void AddHistoryAndCharts()
    {
        AddAll("Thermal History", tr: "Termal Geçmiş", zh: "温度历史", hi: "थर्मल इतिहास", es: "Historial térmico", fr: "Historique thermique");
        AddAll("History & Compare", tr: "Geçmiş ve Kıyasla", zh: "历史与对比", hi: "इतिहास और तुलना", es: "Historial y comparar", fr: "Historique et comparer");
        AddAll("View past game sessions, compare temperatures before and after maintenance, and export CSV.",
            tr: "Geçmiş oyun oturumlarını görüntüle, bakım öncesi ve sonrası sıcaklıkları kıyasla ve CSV dışa aktar.",
            zh: "查看历史游戏记录，对比维护前后的温度变化，并导出 CSV。",
            hi: "पिछले गेम सत्र देखें, रखरखाव से पहले और बाद के तापमान की तुलना करें और CSV निर्यात करें।",
            es: "Consulta sesiones pasadas, compara temperaturas antes y después del mantenimiento y exporta a CSV.",
            fr: "Consultez les sessions passées, comparez les températures avant et après entretien et exportez en CSV.");
        AddAll("Session History & Thermal Comparison", tr: "Oturum Geçmişi ve Termal Kıyaslama", zh: "游戏记录与温度对比", hi: "सत्र इतिहास और थर्मल तुलना", es: "Historial de sesiones y comparación térmica", fr: "Historique des sessions et comparaison thermique");
        AddAll("Filter by Game", tr: "Oyuna Göre Filtrele", zh: "按游戏筛选", hi: "गेम के अनुसार फ़िल्टर करें", es: "Filtrar por juego", fr: "Filtrer par jeu");
        AddAll("All Games", tr: "Tüm Oyunlar", zh: "所有游戏", hi: "सभी गेम", es: "Todos los juegos", fr: "Tous les jeux");
        AddAll(SessionsCountEn, tr: "{0} oturum", zh: "{0} 条记录", hi: "{0} सत्र", es: "{0} sesiones", fr: "{0} sessions");
        AddAll("Recorded Sessions", tr: "Kayıtlı Oturumlar", zh: "已记录的会话", hi: "दर्ज किए गए सत्र", es: "Sesiones registradas", fr: "Sessions enregistrées");
        AddAll("No game sessions recorded yet. Enable Game Summary and play for at least one minute.",
            tr: "Henüz kayıtlı oyun oturumu yok. Oyun Özetini açın ve en az bir dakika oynayın.",
            zh: "尚无游戏记录。请启用游戏总结并游玩至少一分钟。",
            hi: "अभी तक कोई गेम सत्र दर्ज नहीं हुआ। गेम सारांश चालू करें और कम से कम एक मिनट खेलें।",
            es: "Aún no hay sesiones registradas. Activa Resumen del juego y juega al menos un minuto.",
            fr: "Aucune session enregistrée. Activez Résumé du jeu et jouez au moins une minute.");
        AddAll("Session Note", tr: "Oturum Notu", zh: "会话备注", hi: "सत्र नोट", es: "Nota de sesión", fr: "Note de session");
        AddAll("Add a label such as Before repaste or After fan cleaning.",
            tr: "Örn. Macun öncesi veya Fan temizliği sonrası gibi bir etiket ekleyin.",
            zh: "添加标签，例如“换硅脂前”或“清灰后”。",
            hi: "जैसे थर्मल पेस्ट से पहले या पंखा सफाई के बाद जैसा लेबल जोड़ें।",
            es: "Añade una etiqueta como Antes de pasta térmica o Tras limpiar ventiladores.",
            fr: "Ajoutez un libellé tel que Avant pâte thermique ou Après nettoyage des ventilateurs.");
        AddAll("Save Note", tr: "Notu Kaydet", zh: "保存备注", hi: "नोट सहेजें", es: "Guardar nota", fr: "Enregistrer la note");
        AddAll("Thermal Comparison", tr: "Termal Kıyaslama", zh: "温度对比", hi: "थर्मल तुलना", es: "Comparación térmica", fr: "Comparaison thermique");
        AddAll("Baseline (Before)", tr: "Referans (Önce)", zh: "基准（之前）", hi: "आधार (पहले)", es: "Base (Antes)", fr: "Référence (Avant)");
        AddAll("Compare (After)", tr: "Kıyaslanan (Sonra)", zh: "对比（之后）", hi: "तुलना (बाद में)", es: "Comparar (Después)", fr: "Comparer (Après)");
        AddAll("Select two sessions to compare temperatures and power.",
            tr: "Sıcaklık ve güç değerlerini kıyaslamak için iki oturum seçin.",
            zh: "选择两次记录以对比温度和功耗。",
            hi: "तापमान और पावर की तुलना करने के लिए दो सत्र चुनें।",
            es: "Selecciona dos sesiones para comparar temperaturas y consumo.",
            fr: "Sélectionnez deux sessions pour comparer les températures et la puissance.");
        AddAll("Metric", tr: "Ölçüm", zh: "指标", hi: "माप", es: "Métrica", fr: "Mesure");
        AddAll("Difference", tr: "Fark", zh: "差值", hi: "अंतर", es: "Diferencia", fr: "Différence");
        AddAll("CPU Average", tr: "CPU Ortalama", zh: "CPU 平均", hi: "CPU औसत", es: "CPU media", fr: "CPU moyenne");
        AddAll("CPU Peak", tr: "CPU En Yüksek", zh: "CPU 峰值", hi: "CPU अधिकतम", es: "CPU máxima", fr: "CPU maximale");
        AddAll("GPU Average", tr: "GPU Ortalama", zh: "GPU 平均", hi: "GPU औसत", es: "GPU media", fr: "GPU moyenne");
        AddAll("GPU Peak", tr: "GPU En Yüksek", zh: "GPU 峰值", hi: "GPU अधिकतम", es: "GPU máxima", fr: "GPU maximale");
        AddAll("CPU Power", tr: "CPU Gücü", zh: "CPU 功耗", hi: "CPU पावर", es: "Consumo CPU", fr: "Puissance CPU");
        AddAll("GPU Power", tr: "GPU Gücü", zh: "GPU 功耗", hi: "GPU पावर", es: "Consumo GPU", fr: "Puissance GPU");
        AddAll("Export CSV", tr: "CSV Dışa Aktar", zh: "导出 CSV", hi: "CSV निर्यात करें", es: "Exportar CSV", fr: "Exporter CSV");
        AddAll("Delete", tr: "Sil", zh: "删除", hi: "हटाएँ", es: "Eliminar", fr: "Supprimer");
        AddAll("Clear All", tr: "Tümünü Temizle", zh: "全部清除", hi: "सभी साफ़ करें", es: "Borrar todo", fr: "Tout effacer");
        AddAll("Session note saved.", tr: "Oturum notu kaydedildi.", zh: "会话备注已保存。", hi: "सत्र नोट सहेजा गया।", es: "Nota de sesión guardada.", fr: "Note de session enregistrée.");
        AddAll("Session removed.", tr: "Oturum silindi.", zh: "会话已删除。", hi: "सत्र हटाया गया।", es: "Sesión eliminada.", fr: "Session supprimée.");
        AddAll("Session history cleared.", tr: "Oturum geçmişi temizlendi.", zh: "会话历史已清除。", hi: "सत्र इतिहास साफ़ किया गया।", es: "Historial de sesiones borrado.", fr: "Historique des sessions effacé.");
        AddAll(ExportedCsvEn, tr: "{0} konumuna aktarıldı", zh: "已导出至 {0}", hi: "{0} में निर्यात किया गया", es: "Exportado a {0}", fr: "Exporté vers {0}");

        // Battery Health History
        AddAll("History", tr: "Geçmiş", zh: "历史", hi: "इतिहास", es: "Historial", fr: "Historique");
        AddAll("View battery health and wear level chart over time and export CSV.",
            tr: "Zaman içindeki pil sağlığı ve aşınma grafiğini görüntüle ve CSV dışa aktar.",
            zh: "查看电池健康度和损耗随时间变化的图表，并导出 CSV。",
            hi: "समय के साथ बैटरी स्वास्थ्य और घिसाव का ग्राफ़ देखें और CSV निर्यात करें।",
            es: "Consulta el gráfico de salud y desgaste de la batería a lo largo del tiempo y exporta a CSV.",
            fr: "Consultez le graphique de santé et d'usure de la batterie dans le temps et exportez en CSV.");
        AddAll("Battery Health History", tr: "Pil Sağlığı Geçmişi", zh: "电池健康历史", hi: "बैटरी स्वास्थ्य इतिहास", es: "Historial de salud de batería", fr: "Historique de santé batterie");
        AddAll("Current Health", tr: "Güncel Sağlık", zh: "当前健康度", hi: "वर्तमान स्वास्थ्य", es: "Salud actual", fr: "Santé actuelle");
        AddAll("Current Wear", tr: "Güncel Aşınma", zh: "当前损耗", hi: "वर्तमान घिसाव", es: "Desgaste actual", fr: "Usure actuelle");
        AddAll("Total Change", tr: "Toplam Değişim", zh: "总变化", hi: "कुल बदलाव", es: "Cambio total", fr: "Évolution totale");
        AddAll("Cycles", tr: "Döngü", zh: "循环次数", hi: "चक्र", es: "Ciclos", fr: "Cycles");
        AddAll("Battery Trend", tr: "Pil Eğilimi", zh: "电池趋势", hi: "बैटरी रुझान", es: "Tendencia de batería", fr: "Tendance batterie");
        AddAll("Health %", tr: "Sağlık %", zh: "健康度 %", hi: "स्वास्थ्य %", es: "Salud %", fr: "Santé %");
        AddAll("Wear %", tr: "Aşınma %", zh: "损耗 %", hi: "घिसाव %", es: "Desgaste %", fr: "Usure %");
        AddAll("Recorded Readings", tr: "Kayıtlı Ölçümler", zh: "已记录的读数", hi: "दर्ज रीडिंग", es: "Lecturas registradas", fr: "Mesures enregistrées");
        AddAll("Record Now", tr: "Şimdi Kaydet", zh: "立即记录", hi: "अभी दर्ज करें", es: "Registrar ahora", fr: "Enregistrer maintenant");
        AddAll("No battery history recorded yet.", tr: "Henüz pil geçmişi kaydı yok.", zh: "尚无电池历史记录。", hi: "अभी तक कोई बैटरी इतिहास दर्ज नहीं है।", es: "Aún no hay historial de batería.", fr: "Aucun historique de batterie enregistré.");
        AddAll("Hover over the chart to inspect a reading.",
            tr: "Detay görmek için grafiğin üzerine gelin.",
            zh: "将鼠标悬停在图表上以查看详细读数。",
            hi: "रीडिंग देखने के लिए ग्राफ़ पर कर्सर ले जाएँ।",
            es: "Pasa el cursor sobre el gráfico para inspeccionar una lectura.",
            fr: "Survolez le graphique pour inspecter une mesure.");
        AddAll("Battery health snapshot recorded.", tr: "Pil sağlığı ölçümü kaydedildi.", zh: "已记录电池健康快照。", hi: "बैटरी स्वास्थ्य रीडिंग दर्ज की गई।", es: "Lectura de salud de batería registrada.", fr: "Mesure de santé batterie enregistrée.");
        AddAll("Battery health history cleared.", tr: "Pil sağlığı geçmişi temizlendi.", zh: "电池健康历史已清除。", hi: "बैटरी स्वास्थ्य इतिहास साफ़ किया गया।", es: "Historial de salud de batería borrado.", fr: "Historique de santé batterie effacé.");
    }
}
