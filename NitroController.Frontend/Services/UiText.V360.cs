using System.Collections.Generic;

namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    private static void AddV360Localization()
    {
        AddV360(Chinese, new Dictionary<string, string>
        {
            ["Allow toggling Nitro-Controller from any keyboard using Ctrl+Alt+P in addition to the Nitro/Predator key."] = "除 Nitro/Predator 键外，允许在任意键盘上使用 Ctrl+Alt+P 显示或隐藏 Nitro-Controller。",
            ["Artist"] = "艺术家",
            ["Automatically pop up the media flyout when a track changes on its own. When off, it only appears on media key presses."] = "切歌时自动弹出媒体浮窗。关闭后仅在按下媒体键时显示。",
            ["Auto-Show Media on Track Change"] = "切歌时自动显示媒体浮窗",
            ["Blur"] = "背景模糊",
            ["Choose the Windows DWM blur material: Acrylic (frosted glass), Mica / Mica Alt (Win11 wallpaper tint), or Aero Blur (clear glass)."] = "选择 Windows DWM 模糊材质：Acrylic（磨砂玻璃）、Mica / Mica Alt（Win11 壁纸着色）或 Aero Blur（透明玻璃）。",
            ["Dynamically steps down CPU boost after sustained high temperature near your thermal limit and scales fan floor by power mode, restoring your selected boost mode once cooled."] = "当 CPU 温度持续接近温控上限时动态降低睿频，并按电源模式调整风扇转速下限；降温后自动恢复所选睿频模式。",
            ["Enable Windows DWM translucent blur backdrop across all Nitro-Controller windows, dropdowns, tooltips, toasts, and tray menus."] = "在所有 Nitro-Controller 窗口、下拉菜单、提示框、通知卡片和托盘菜单中启用 Windows DWM 半透明模糊背景。",
            ["Media Player Flyout"] = "媒体播放器浮窗",
            ["Next"] = "下一曲",
            ["Play / Pause"] = "播放 / 暂停",
            ["Previous"] = "上一曲",
            ["Show a top-left frosted glass media player card when media keys are pressed."] = "按下媒体键时在左上角显示毛玻璃媒体播放器卡片。",
            ["Spotify"] = "Spotify",
            ["Switch media source"] = "切换媒体来源",
            ["Track Title"] = "曲目标题",
            ["Turn off keyboard lighting when the display turns off and restore it when the screen wakes."] = "屏幕熄灭时关闭键盘背光，屏幕唤醒时自动恢复。",
            ["Turn Off With Display"] = "随屏幕关闭背光",
            ["Turn Off On Battery"] = "使用电池时关闭背光",
            ["Turn off keyboard lighting on battery and restore it when plugged in. Raising Fn brightness turns it back on until the next power change."] = "使用电池时关闭键盘背光，接通电源后恢复。用 Fn 调高亮度可重新点亮，直到下次切换电源。",
        });

        AddV360(Hindi, new Dictionary<string, string>
        {
            ["Allow toggling Nitro-Controller from any keyboard using Ctrl+Alt+P in addition to the Nitro/Predator key."] = "Nitro/Predator कुंजी के अलावा किसी भी कीबोर्ड से Ctrl+Alt+P द्वारा Nitro-Controller को टॉगल करने की अनुमति दें।",
            ["Artist"] = "कलाकार",
            ["Automatically pop up the media flyout when a track changes on its own. When off, it only appears on media key presses."] = "ट्रैक अपने आप बदलने पर मीडिया फ़्लाईआउट स्वतः दिखाएँ। बंद होने पर यह केवल मीडिया कुंजी दबाने पर दिखता है।",
            ["Auto-Show Media on Track Change"] = "ट्रैक बदलने पर मीडिया स्वतः दिखाएँ",
            ["Blur"] = "ब्लर",
            ["Choose the Windows DWM blur material: Acrylic (frosted glass), Mica / Mica Alt (Win11 wallpaper tint), or Aero Blur (clear glass)."] = "Windows DWM ब्लर सामग्री चुनें: Acrylic (फ़्रॉस्टेड ग्लास), Mica / Mica Alt (Win11 वॉलपेपर टिंट), या Aero Blur (क्लियर ग्लास)।",
            ["Dynamically steps down CPU boost after sustained high temperature near your thermal limit and scales fan floor by power mode, restoring your selected boost mode once cooled."] = "थर्मल सीमा के पास लगातार उच्च तापमान रहने पर CPU बूस्ट को धीरे-धीरे कम करता है और पावर मोड के अनुसार फ़ैन की न्यूनतम गति तय करता है; ठंडा होने पर चुना गया बूस्ट मोड वापस लाता है।",
            ["Enable Windows DWM translucent blur backdrop across all Nitro-Controller windows, dropdowns, tooltips, toasts, and tray menus."] = "सभी Nitro-Controller विंडो, ड्रॉपडाउन, टूलटिप, टोस्ट और ट्रे मेनू में Windows DWM पारदर्शी ब्लर बैकड्रॉप सक्षम करें।",
            ["Media Player Flyout"] = "मीडिया प्लेयर फ़्लाईआउट",
            ["Next"] = "अगला",
            ["Play / Pause"] = "चलाएँ / रोकें",
            ["Previous"] = "पिछला",
            ["Show a top-left frosted glass media player card when media keys are pressed."] = "मीडिया कुंजियाँ दबाने पर ऊपर-बाएँ फ़्रॉस्टेड ग्लास मीडिया प्लेयर कार्ड दिखाएँ।",
            ["Spotify"] = "Spotify",
            ["Switch media source"] = "मीडिया स्रोत बदलें",
            ["Track Title"] = "ट्रैक शीर्षक",
            ["Turn off keyboard lighting when the display turns off and restore it when the screen wakes."] = "डिस्प्ले बंद होने पर कीबोर्ड बैकलाइट बंद करें और स्क्रीन जागने पर वापस चालू करें।",
            ["Turn Off With Display"] = "डिस्प्ले के साथ बंद करें",
            ["Turn Off On Battery"] = "बैटरी पर बंद करें",
            ["Turn off keyboard lighting on battery and restore it when plugged in. Raising Fn brightness turns it back on until the next power change."] = "बैटरी पर कीबोर्ड लाइट बंद करें और चार्जर लगाने पर वापस चालू करें। Fn से चमक बढ़ाने पर लाइट अगले पावर बदलाव तक फिर चालू रहती है।",
        });

        AddV360(Spanish, new Dictionary<string, string>
        {
            ["Allow toggling Nitro-Controller from any keyboard using Ctrl+Alt+P in addition to the Nitro/Predator key."] = "Permite mostrar u ocultar Nitro-Controller desde cualquier teclado con Ctrl+Alt+P además de la tecla Nitro/Predator.",
            ["Artist"] = "Artista",
            ["Automatically pop up the media flyout when a track changes on its own. When off, it only appears on media key presses."] = "Muestra automáticamente el panel multimedia cuando cambia la pista. Si está desactivado, solo aparece al pulsar teclas multimedia.",
            ["Auto-Show Media on Track Change"] = "Mostrar multimedia al cambiar de pista",
            ["Blur"] = "Desenfoque",
            ["Choose the Windows DWM blur material: Acrylic (frosted glass), Mica / Mica Alt (Win11 wallpaper tint), or Aero Blur (clear glass)."] = "Elige el material de desenfoque DWM de Windows: Acrylic (vidrio esmerilado), Mica / Mica Alt (tinte del fondo en Win11) o Aero Blur (vidrio claro).",
            ["Dynamically steps down CPU boost after sustained high temperature near your thermal limit and scales fan floor by power mode, restoring your selected boost mode once cooled."] = "Reduce dinámicamente el boost de CPU tras temperatura alta sostenida cerca del límite térmico y ajusta el mínimo de ventilador según el modo de energía, restaurando el boost elegido al enfriarse.",
            ["Enable Windows DWM translucent blur backdrop across all Nitro-Controller windows, dropdowns, tooltips, toasts, and tray menus."] = "Activa el fondo translúcido con desenfoque DWM de Windows en todas las ventanas, desplegables, avisos y menús de Nitro-Controller.",
            ["Media Player Flyout"] = "Panel de reproductor multimedia",
            ["Next"] = "Siguiente",
            ["Play / Pause"] = "Reproducir / Pausar",
            ["Previous"] = "Anterior",
            ["Show a top-left frosted glass media player card when media keys are pressed."] = "Muestra una tarjeta multimedia translúcida en la esquina superior izquierda al pulsar teclas multimedia.",
            ["Spotify"] = "Spotify",
            ["Switch media source"] = "Cambiar fuente multimedia",
            ["Track Title"] = "Título de la pista",
            ["Turn off keyboard lighting when the display turns off and restore it when the screen wakes."] = "Apaga la iluminación del teclado cuando se apaga la pantalla y la restaura al encenderse.",
            ["Turn Off With Display"] = "Apagar con la pantalla",
            ["Turn Off On Battery"] = "Apagar con batería",
            ["Turn off keyboard lighting on battery and restore it when plugged in. Raising Fn brightness turns it back on until the next power change."] = "Apaga la luz del teclado con batería y la restaura al conectar el cargador. Subir el brillo con Fn la enciende de nuevo hasta el próximo cambio de alimentación.",
        });

        AddV360(French, new Dictionary<string, string>
        {
            ["Allow toggling Nitro-Controller from any keyboard using Ctrl+Alt+P in addition to the Nitro/Predator key."] = "Permet d’afficher ou masquer Nitro-Controller depuis n’importe quel clavier avec Ctrl+Alt+P en plus de la touche Nitro/Predator.",
            ["Artist"] = "Artiste",
            ["Automatically pop up the media flyout when a track changes on its own. When off, it only appears on media key presses."] = "Affiche automatiquement la carte multimédia lors d’un changement de piste. Désactivé, elle n’apparaît qu’avec les touches multimédias.",
            ["Auto-Show Media on Track Change"] = "Afficher le lecteur au changement de piste",
            ["Blur"] = "Flou",
            ["Choose the Windows DWM blur material: Acrylic (frosted glass), Mica / Mica Alt (Win11 wallpaper tint), or Aero Blur (clear glass)."] = "Choisissez le matériau de flou DWM Windows : Acrylic (verre dépoli), Mica / Mica Alt (teinte du fond Win11) ou Aero Blur (verre clair).",
            ["Dynamically steps down CPU boost after sustained high temperature near your thermal limit and scales fan floor by power mode, restoring your selected boost mode once cooled."] = "Réduit dynamiquement le boost CPU après une température élevée soutenue proche de la limite thermique et adapte le plancher ventilateur au mode d’alimentation, puis restaure votre mode boost après refroidissement.",
            ["Enable Windows DWM translucent blur backdrop across all Nitro-Controller windows, dropdowns, tooltips, toasts, and tray menus."] = "Active l’arrière-plan flouté translucide Windows DWM sur toutes les fenêtres, listes déroulantes, infobulles, notifications et menus de Nitro-Controller.",
            ["Media Player Flyout"] = "Carte lecteur multimédia",
            ["Next"] = "Suivant",
            ["Play / Pause"] = "Lecture / Pause",
            ["Previous"] = "Précédent",
            ["Show a top-left frosted glass media player card when media keys are pressed."] = "Affiche une carte multimédia en verre dépoli en haut à gauche lors de l’appui sur les touches multimédias.",
            ["Spotify"] = "Spotify",
            ["Switch media source"] = "Changer de source multimédia",
            ["Track Title"] = "Titre du morceau",
            ["Turn off keyboard lighting when the display turns off and restore it when the screen wakes."] = "Éteint le rétroéclairage du clavier lorsque l’écran s’éteint et le restaure au réveil de l’écran.",
            ["Turn Off With Display"] = "Éteindre avec l’écran",
            ["Turn Off On Battery"] = "Éteindre sur batterie",
            ["Turn off keyboard lighting on battery and restore it when plugged in. Raising Fn brightness turns it back on until the next power change."] = "Éteint l’éclairage du clavier sur batterie et le rétablit sur secteur. Augmenter la luminosité avec Fn le rallume jusqu’au prochain changement d’alimentation.",
        });

        AddV360(Turkish, new Dictionary<string, string>
        {
            ["Allow toggling Nitro-Controller from any keyboard using Ctrl+Alt+P in addition to the Nitro/Predator key."] = "Nitro/Predator tuşuna ek olarak herhangi bir klavyeden Ctrl+Alt+P ile Nitro-Controller penceresini açıp kapatmaya izin verir.",
            ["Artist"] = "Sanatçı",
            ["Automatically pop up the media flyout when a track changes on its own. When off, it only appears on media key presses."] = "Şarkı kendiliğinden değiştiğinde medya kartını otomatik gösterir. Kapalıyken yalnızca medya tuşlarına basıldığında görünür.",
            ["Auto-Show Media on Track Change"] = "Şarkı Değişince Medyayı Otomatik Göster",
            ["Blur"] = "Bulanıklık (Blur)",
            ["Choose the Windows DWM blur material: Acrylic (frosted glass), Mica / Mica Alt (Win11 wallpaper tint), or Aero Blur (clear glass)."] = "Windows DWM bulanıklık materyalini seçin: Acrylic (buzlu cam), Mica / Mica Alt (Win11 duvar kağıdı tonu) veya Aero Blur (berrak cam).",
            ["Dynamically steps down CPU boost after sustained high temperature near your thermal limit and scales fan floor by power mode, restoring your selected boost mode once cooled."] = "Sıcaklık termal sınıra yakın seyrettiğinde CPU boost seviyesini kademeli düşürür ve fan tabanını güç moduna göre ölçekler; soğuyunca seçili boost modunu geri yükler.",
            ["Enable Windows DWM translucent blur backdrop across all Nitro-Controller windows, dropdowns, tooltips, toasts, and tray menus."] = "Tüm Nitro-Controller pencereleri, açılır menüler, ipuçları, bildirimler ve tepsi menülerinde yarı saydam Windows DWM bulanıklığını etkinleştirir.",
            ["Media Player Flyout"] = "Medya Oynatıcı Kartı",
            ["Next"] = "Sonraki",
            ["Play / Pause"] = "Oynat / Duraklat",
            ["Previous"] = "Önceki",
            ["Show a top-left frosted glass media player card when media keys are pressed."] = "Medya tuşlarına basıldığında sol üstte buzlu cam medya oynatıcı kartı gösterir.",
            ["Spotify"] = "Spotify",
            ["Switch media source"] = "Medya kaynağını değiştir",
            ["Track Title"] = "Parça Adı",
            ["Turn off keyboard lighting when the display turns off and restore it when the screen wakes."] = "Ekran kapandığında klavye aydınlatmasını kapatır ve ekran uyandığında geri açar.",
            ["Turn Off With Display"] = "Ekranla Birlikte Kapat",
            ["Turn Off On Battery"] = "Pildeyken Kapat",
            ["Turn off keyboard lighting on battery and restore it when plugged in. Raising Fn brightness turns it back on until the next power change."] = "Pile geçince klavye ışığını kapatır, şarj takılınca geri açar. Fn ile parlaklığı artırmak ışığı bir sonraki güç değişimine kadar yeniden açar.",
        });
    }

    private static void AddV360(Dictionary<string, string> target, Dictionary<string, string> entries)
    {
        foreach (var kv in entries)
            target[kv.Key] = kv.Value;
    }
}
