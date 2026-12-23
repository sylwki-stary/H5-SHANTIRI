using System.Windows;

namespace Shantiri.Themes;

public static class Theme
{
    private static readonly Uri Source = new("/Shantiri.Themes;component/Theme.xaml", UriKind.Relative);

    /// <summary>Wczytuje motyw dla całego programu. Menu i dymki leżą poza drzewem okna, dlatego nie wystarczą zasoby okna.</summary>
    public static void Apply(Application application)
    {
        if (application.Resources.MergedDictionaries.All(dictionary => dictionary.Source != Source))
            application.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = Source });
    }

    /// <summary>Nazwane zasoby jednego typu, na przykład kolory albo ikony, według nazwy.</summary>
    public static IReadOnlyList<KeyValuePair<string, T>> Entries<T>() =>
    [
        .. new ResourceDictionary { Source = Source }.MergedDictionaries
            .SelectMany(dictionary => dictionary.Keys.OfType<string>().Select(key => (key, value: dictionary[key])))
            .Where(entry => entry.value is T)
            .Select(entry => KeyValuePair.Create(entry.key, (T)entry.value))
            .OrderBy(entry => entry.Key, StringComparer.Ordinal),
    ];
}
