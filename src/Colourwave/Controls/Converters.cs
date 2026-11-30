using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Colourwave.Controls;

public sealed class InverseBoolToVisibility : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c) => v is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => v is Visibility.Collapsed;
}

public sealed class InverseBool : IValueConverter
{
    public object Convert(object v, Type t, object p, CultureInfo c) => v is not true;
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => v is not true;
}

/// <summary>Null/empty → Collapsed. Parameter "invert" flips it.</summary>
public sealed class NullToVisibility : IValueConverter
{
    public object Convert(object? v, Type t, object? p, CultureInfo c)
    {
        bool empty = v == null || v is string s && s.Length == 0;
        if (p as string == "invert") empty = !empty;
        return empty ? Visibility.Collapsed : Visibility.Visible;
    }
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => Binding.DoNothing;
}

/// <summary>Two-way "value equals parameter" for radio buttons bound to a string/int/enum property.</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? v, Type t, object? p, CultureInfo c) => string.Equals(v?.ToString(), p?.ToString(), StringComparison.Ordinal);
    public object ConvertBack(object v, Type t, object p, CultureInfo c)
    {
        if (v is not true) return Binding.DoNothing;
        if (t.IsEnum) return Enum.Parse(t, p.ToString()!);
        if (t == typeof(int)) return int.Parse(p.ToString()!, CultureInfo.InvariantCulture);
        return p;
    }
}

public sealed class EqualsToVisibility : IValueConverter
{
    public object Convert(object? v, Type t, object? p, CultureInfo c) => string.Equals(v?.ToString(), p?.ToString(), StringComparison.Ordinal) ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object v, Type t, object p, CultureInfo c) => Binding.DoNothing;
}
