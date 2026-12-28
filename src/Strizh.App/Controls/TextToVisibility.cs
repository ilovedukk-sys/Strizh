using System;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Data;

namespace Strizh.App
{
    /// <summary>Прячет подпись, если писать в ней нечего.</summary>
    public sealed class TextToVisibility : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, string language)
        {
            return string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;
        }

        public object ConvertBack(object value, Type targetType, object parameter, string language)
        {
            throw new NotSupportedException();
        }
    }
}
