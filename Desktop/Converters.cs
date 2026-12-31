using Avalonia;
using Avalonia.Data.Converters;
using System.Globalization;

namespace Desktop;

internal sealed class IndentPixelsConverter : IValueConverter
{
    public static readonly IndentPixelsConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        new Thickness(value is double px ? px : 0, 0, 0, 0);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

internal sealed class RowIconConverter : IValueConverter
{
    public static readonly RowIconConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        UiIcons.ForRow(value is RowIcon icon ? icon : RowIcon.Folder);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

internal sealed class RowIsSessionConverter : IValueConverter
{
    public static readonly RowIsSessionConverter Instance = new();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool isSession = value is RowType kind && kind == RowType.Session;
        return parameter is string s && s == "invert" ? !isSession : isSession;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
