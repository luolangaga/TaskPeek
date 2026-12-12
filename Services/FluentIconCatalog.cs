using Microsoft.UI.Xaml.Data;

namespace TubaWinUi3.Services;

/// <summary>对话框标题的字形（独立版不带图标主题系统，统一走 Fluent 字形）。</summary>
internal static class FluentIconCatalog
{
    internal static string? AssetFor(string glyph) => null;

    internal static string GlyphForTitle(string title)
    {
        if (title.Contains("删除") || title.Contains("清空")) return "\uE74D";
        if (title.Contains("错误") || title.Contains("失败")) return "\uEA39";
        if (title.Contains("警告") || title.Contains("权限")) return "\uE7BA";
        if (title.Contains("保存") || title.Contains("导出")) return "\uE74E";
        return "\uE946";
    }
}

public sealed class DialogTitleGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) =>
        FluentIconCatalog.GlyphForTitle(value?.ToString() ?? "");
    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}

public sealed class DialogTitleImageConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => "";
    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}

public sealed class DialogTitleGlyphOnlyConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, string language) => true;
    public object ConvertBack(object value, Type targetType, object parameter, string language) => throw new NotSupportedException();
}
