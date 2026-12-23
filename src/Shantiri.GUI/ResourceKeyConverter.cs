using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Shantiri.GUI;

/// <summary>Zamienia klucz z opisu widoku na zasób z motywu. Pierwsza wartość to element, druga to klucz.</summary>
public sealed class ResourceKeyConverter : IMultiValueConverter
{
    public object? Convert(object[] values, Type targetType, object? parameter, CultureInfo culture) =>
        values is [FrameworkElement element, string key] ? element.FindResource(key) : null;

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
