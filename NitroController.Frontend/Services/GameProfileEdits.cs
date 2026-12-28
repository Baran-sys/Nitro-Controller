using System.Runtime.CompilerServices;
using System.Text.Json;
using NitroController.Mode;

namespace NitroController.Frontend.Services;

/// <summary>Remembers the saved state of each game, to notice edits and to undo them.</summary>
internal sealed class GameProfileEdits
{
    private readonly ConditionalWeakTable<GameProfile, string> _saved = new();

    public void MarkSaved(GameProfile game) => _saved.AddOrUpdate(game, JsonSerializer.Serialize(game));

    public void MarkSaved(IEnumerable<GameProfile> games)
    {
        foreach (GameProfile game in games) MarkSaved(game);
    }

    public bool IsEdited(GameProfile game) =>
        _saved.TryGetValue(game, out string? saved) && saved != JsonSerializer.Serialize(game);

    /// <summary>Returns the game as it was saved, as a new object that counts as saved.</summary>
    public GameProfile Restore(GameProfile game)
    {
        if (!_saved.TryGetValue(game, out string? saved)) return game;
        GameProfile restored = JsonSerializer.Deserialize<GameProfile>(saved)!;
        MarkSaved(restored);
        return restored;
    }
}
