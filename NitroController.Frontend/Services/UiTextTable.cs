namespace NitroController.Frontend.Services;

/// <summary>
/// One language's translations, keyed by the English text. A key that is written twice keeps the last value,
/// as in a plain dictionary, and is listed in <see cref="DuplicateKeys"/> so the tests can report it.
/// </summary>
internal sealed class UiTextTable() : Dictionary<string, string>(StringComparer.Ordinal)
{
    private readonly List<string> _duplicateKeys = [];

    public IReadOnlyList<string> DuplicateKeys => _duplicateKeys;

    public new string this[string key]
    {
        get => base[key];
        set
        {
            if (!TryAdd(key, value))
            {
                _duplicateKeys.Add(key);
                base[key] = value;
            }
        }
    }
}
