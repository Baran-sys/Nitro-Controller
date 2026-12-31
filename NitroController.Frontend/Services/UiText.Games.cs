namespace NitroController.Frontend.Services;

internal static partial class UiText
{
    static UiText()
    {
        AddLightingDirections();
        AddLightingSettings();
        AddNitroFanControls();
        AddPawnIoSetup();
        AddStartupSafety();
        AddExternalTuning();
        AddPowerPlans();
        AddCpuSpeedAndHeat();
        AddSummaryCoresWelcome();
        AddHistoryAndCharts();
        AddPhase2Localization();
        AddV360Localization();
        AddCompetitiveFeaturesLocalization();
        Add(Chinese, "游戏", "游戏模式", "添加游戏", "移除", "选择游戏可执行文件");
        Add(Hindi, "गेम", "गेम मोड", "गेम जोड़ें", "हटाएँ", "गेम की निष्पादन योग्य फ़ाइल चुनें");
        Add(Spanish, "Juegos", "Modo de juego", "Añadir juego", "Eliminar", "Seleccionar el ejecutable del juego");
        Add(French, "Jeux", "Mode jeu", "Ajouter un jeu", "Supprimer", "Choisir l’exécutable du jeu");
        Add(Turkish, "Oyunlar", "Oyun Modu", "Oyun Ekle", "Kaldır", "Oyun yürütülebilir dosyasını seçin");
    }

    private static void Add(UiTextTable table, string games, string mode, string add, string remove,
        string executable)
    {
        table["Games"] = games;
        table["Game Mode"] = mode;
        table["Add"] = add;
        table["Remove"] = remove;
        table["Select a game executable"] = executable;
    }
}
