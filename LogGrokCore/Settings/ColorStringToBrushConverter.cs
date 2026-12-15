using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace LogGrokCore.Settings
{
    // Converts a color string of the settings to a frozen brush.
    // An empty or an invalid value gives UnsetValue, so the property keeps
    // the value of the style or of the parent.
    public class ColorStringToBrushConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not string colorString || colorString.Length == 0)
                return DependencyProperty.UnsetValue;

            try
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colorString));
                brush.Freeze();
                return brush;
            }
            catch (FormatException)
            {
                return DependencyProperty.UnsetValue;
            }
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return DependencyProperty.UnsetValue;
        }
    }
}
