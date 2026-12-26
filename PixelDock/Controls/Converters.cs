using System.Collections;
using System.Globalization;
using System.Windows.Data;
using PixelDock.Models;

namespace PixelDock.Controls;

/// <summary>Sums PhotoLibrary.MediaCount over a CollectionViewGroup's items (sidebar group header).</summary>
public class GroupMediaCountConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is IEnumerable items ? items.OfType<PhotoLibrary>().Sum(l => l.MediaCount).ToString() : "";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
