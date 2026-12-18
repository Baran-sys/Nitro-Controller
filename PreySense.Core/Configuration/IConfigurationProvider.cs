using System;

namespace PreySense.Core.Configuration;

/// <summary>
/// Injectable abstraction over <see cref="ConfigurationService"/> so Core services
/// can be unit-tested cleanly without static singleton coupling.
/// </summary>
public interface IConfigurationProvider
{
    PreySenseConfig GetCurrent();
    void Update(Action<PreySenseConfig> mutator);
}

public sealed class DefaultConfigurationProvider : IConfigurationProvider
{
    public static DefaultConfigurationProvider Instance { get; } = new();
    public PreySenseConfig GetCurrent() => ConfigurationService.Instance.GetCurrent();
    public void Update(Action<PreySenseConfig> mutator) => ConfigurationService.Instance.Update(mutator);
}
