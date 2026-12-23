using System.Reflection;
using System.Text.Json;

namespace PingCodeDownloader;

internal static class Language
{
    internal static string Current { get; set; } =
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "zh" ? "zh" : "en";
    private static readonly Dictionary<string, string> English = ReadEnglish();

    private static Dictionary<string, string> ReadEnglish()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("English.json")!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    internal static string T(string key, params object[] values)
    {
        string text = Current == "en" ? English.GetValueOrDefault(key, key) : key;
        return values.Length == 0 ? text : string.Format(text, values);
    }
}
