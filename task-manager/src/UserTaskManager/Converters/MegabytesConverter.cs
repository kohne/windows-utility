using System.Globalization;
using System.Windows.Data;

namespace UserTaskManager.Converters;

/// <summary>MB の数値を「12.3 MB」に。負の値（取得できなかった）は「—」。</summary>
public sealed class MegabytesConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is double d && d >= 0 ? d.ToString("N1", culture) + " MB" : "—";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
