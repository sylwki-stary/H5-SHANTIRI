namespace Shantiri.Core;

/// <summary>Wspólny stan programu, który Host składa z modułów i przekazuje do GUI.</summary>
public sealed class CoreSession
{
    public CoreSession(IEnumerable<IShantiriModule> modules)
    {
        Modules = [.. modules];
        var duplicate = Modules.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new ArgumentException($"Moduł dodany dwa razy: {duplicate.Key}", nameof(modules));
    }

    public IReadOnlyList<IShantiriModule> Modules { get; }
}
