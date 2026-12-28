using System;
using System.Globalization;
using System.Windows.Data;

namespace Plugin.DefectCoat.Controls
{
    /// <summary>
    /// 未计算的特征值（NaN/Infinity）在界面上显示空白，避免出现 "NaN"。
    /// 特征按需计算，缺失时摘要行用 double.NaN 占位。
    /// </summary>
    public sealed class NaNToEmptyConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is double d && (double.IsNaN(d) || double.IsInfinity(d))) return null;
            return value;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return Binding.DoNothing;
        }
    }
}
