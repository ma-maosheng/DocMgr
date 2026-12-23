using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using DocMgr.Models.Shared;

namespace DocMgr.Views.Shared
{
    /// <summary>
    /// 将页面 DataContext 桥接到不在可视树中的对象（如 <see cref="System.Windows.Controls.DataGridColumn"/>）以便绑定。
    /// </summary>
    public sealed class BindingProxy : Freezable
    {
        public static readonly DependencyProperty DataProperty = DependencyProperty.Register(
            nameof(Data),
            typeof(object),
            typeof(BindingProxy));

        public object? Data
        {
            get => GetValue(DataProperty);
            set => SetValue(DataProperty, value);
        }

        protected override Freezable CreateInstanceCore() => new BindingProxy();
    }

    public class BoolToVisConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool visible)
            {
                return visible ? Visibility.Visible : Visibility.Collapsed;
            }

            return Visibility.Collapsed;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    public class InverseBoolToVisConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool visible)
            {
                return visible ? Visibility.Collapsed : Visibility.Visible;
            }

            return Visibility.Visible;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    /// <summary>
    /// true → N*（默认 1，可通过 ConverterParameter 指定），false → 0，用于折叠侧栏列宽绑定。
    /// </summary>
    public sealed class BoolToStarOrZeroGridLengthConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is not bool expanded || !expanded)
            {
                return new GridLength(0);
            }

            double stars = 1;
            if (parameter != null
                && double.TryParse(parameter.ToString(), NumberStyles.Any, CultureInfo.InvariantCulture, out double parsed)
                && parsed > 0)
            {
                stars = parsed;
            }

            return new GridLength(stars, GridUnitType.Star);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    public class CountToBoolConverter : IValueConverter
    {
        public static CountToBoolConverter Instance { get; } = new();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            return value is int count && count > 0;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    /// <summary>
    /// 与「是」Radio 配对：绑定取反；仅在选中「否」时回写 false，取消选中时不回写（由「是」绑定更新）。
    /// </summary>
    public sealed class InverseBoolRadioConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is bool b ? !b : true;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool isChecked && isChecked)
            {
                return false;
            }

            return Binding.DoNothing;
        }
    }

    /// <summary>
    /// 单选按钮与字符串模式互绑。仅在选中时回写参数，取消选中时不回写。
    /// </summary>
    public sealed class StringMatchRadioConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.Ordinal);

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool isChecked && isChecked)
            {
                return parameter?.ToString() ?? string.Empty;
            }

            return Binding.DoNothing;
        }
    }

    /// <summary>
    /// 业务状态展示文案 → 前景色画刷（DataGrid「业务状态」列共用）。
    /// </summary>
    public sealed class WorkflowStatusForegroundConverter : IValueConverter
    {
        public static WorkflowStatusForegroundConverter Instance { get; } = new();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            string hex = ApplicationWorkflowStatusDisplayColorSupport.ResolveForeground(value as string);
            object? brush = ColorConverter.ConvertFromString(hex);
            if (brush is Color color)
            {
                return new SolidColorBrush(color);
            }

            return new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString(ApplicationWorkflowStatusDisplayColorSupport.DefaultForeground)!);
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();
    }

    /// <summary>
    /// 归还清单切换与单选互绑。仅在选中时回写阶段，取消选中时不回写。
    /// </summary>
    public sealed class ReturnListStageRadioConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
            => value is ReturnListStage stage
               && Enum.TryParse(parameter?.ToString(), out ReturnListStage expected)
               && stage == expected;

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value is bool isChecked
                && isChecked
                && Enum.TryParse(parameter?.ToString(), out ReturnListStage stage))
            {
                return stage;
            }

            return Binding.DoNothing;
        }
    }
}
