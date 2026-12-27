using System.Text.Json;

namespace NitroController.Frontend.Services;

/// <summary>A window that may hold edits the user has not saved yet; it is not closed to save memory.</summary>
internal interface IUnsavedEdits
{
    bool HasUnsavedEdits { get; }
}

/// <summary>Drafts per key, compared with the state they were loaded or last saved in.</summary>
internal sealed class DraftSet<TKey, TDraft> where TKey : notnull where TDraft : class
{
    private readonly Dictionary<TKey, TDraft> _drafts = new();
    private readonly Dictionary<TKey, string> _saved = new();

    public TDraft this[TKey key]
    {
        get => _drafts[key];
        set => _drafts[key] = value;
    }

    public bool ContainsKey(TKey key) => _drafts.ContainsKey(key);

    public bool TryGetValue(TKey key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out TDraft? draft) => _drafts.TryGetValue(key, out draft);

    /// <summary>Adds a draft that equals the saved settings.</summary>
    public void Load(TKey key, TDraft draft)
    {
        _drafts[key] = draft;
        MarkSaved(key);
    }

    public void MarkSaved(TKey key) => _saved[key] = JsonSerializer.Serialize(_drafts[key]);

    public void MarkAllSaved()
    {
        foreach (TKey key in _drafts.Keys) MarkSaved(key);
    }

    public void Clear()
    {
        _drafts.Clear();
        _saved.Clear();
    }

    public bool HasUnsavedEdits =>
        _drafts.Any(pair => !_saved.TryGetValue(pair.Key, out string? saved) || saved != JsonSerializer.Serialize(pair.Value));
}
