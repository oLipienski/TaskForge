using System.Windows.Markup;
using System.Windows.Media;

namespace AdoMyTasks.Theming;

/// <summary>
/// Light and dark colours. The app is written in its light colours; in dark mode every colour is
/// looked up here on its way to the screen. The choice is read once at start-up.
/// </summary>
public static class Theme
{
    /// <summary>Set once by the app before any window is built.</summary>
    public static bool IsDark { get; set; }

    private static readonly Dictionary<string, string> Dark = new(StringComparer.OrdinalIgnoreCase)
    {
        // surfaces
        ["#FFFFFF"] = "#1E1F22", ["#F5F6F8"] = "#17181A", ["#FAFBFC"] = "#232529", ["#F6F8FA"] = "#2A2D31",
        ["#F1F3F5"] = "#2A2D31", ["#ECEEF1"] = "#2E3136", ["#EEF6FF"] = "#1D3350", ["#D6E8FB"] = "#1F4268",
        // lines and borders
        ["#E1E4E8"] = "#3A3D43", ["#C9CED6"] = "#555B64", ["#D5D9E0"] = "#4A4F57", ["#D0D0D0"] = "#6B6B6B",
        // text
        ["#1F2328"] = "#E6E8EB", ["#475467"] = "#B4BCC8", ["#667085"] = "#9AA4B2", ["#98A2B3"] = "#7D8590",
        // accents and status
        ["#0078D4"] = "#3B9BE8", ["#C62828"] = "#FF6B6B", ["#FDECEC"] = "#4A2326", ["#FFF8E1"] = "#453B1B",
        ["#FFF4E0"] = "#4A3A1C", ["#EAF6EC"] = "#1F3A26", ["#D98E00"] = "#F2B03D", ["#D9480F"] = "#FF8A4C",
        ["#7C6FDE"] = "#9D93F0", ["#773B93"] = "#A66BC4", ["#004B50"] = "#2A9D8F",
    };

    public static Color Map(string hex) =>
        (Color)ColorConverter.ConvertFromString(IsDark && Dark.TryGetValue(hex, out var dark) ? dark : hex);
}

/// <summary>XAML: <c>Background="{l:Th #FFFFFF}"</c>, a brush in the current theme.</summary>
public sealed class ThExtension(string hex) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var brush = new SolidColorBrush(Theme.Map(hex));
        brush.Freeze();
        return brush;
    }
}

/// <summary>XAML: <c>Color="{l:ThC #FFFFFF}"</c>, a colour in the current theme.</summary>
public sealed class ThCExtension(string hex) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => Theme.Map(hex);
}
