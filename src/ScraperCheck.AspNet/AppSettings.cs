using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace ScraperCheck.AspNet;

/// <summary>Reads the options from web.config's appSettings: "ScraperCheck:PassHours". Lists have commas between them.</summary>
internal static class AppSettings
{
    private const string Start = "ScraperCheck:";

    public static void Read(NameValueCollection settings, ScraperCheckOptions options)
    {
        foreach (var key in settings.AllKeys)
        {
            if (key is null || !key.StartsWith(Start, StringComparison.OrdinalIgnoreCase)) continue;
            var property = typeof(ScraperCheckOptions).GetProperty(key.Substring(Start.Length), BindingFlags.IgnoreCase | BindingFlags.Public | BindingFlags.Instance);
            var text = settings[key].Trim();
            try
            {
                property!.SetValue(options, Value(property.PropertyType, text));
            }
            catch (Exception error) when (error is NullReferenceException or FormatException or OverflowException or ArgumentException or NotSupportedException)
            {
                throw new System.Configuration.ConfigurationErrorsException(property is null
                    ? $"appSettings: there is no setting \"{key}\"." : $"appSettings: \"{key}\" can't be \"{(key.IndexOf("Key", StringComparison.OrdinalIgnoreCase) >= 0 ? "..." : text)}\" here.");
            }
        }
    }

    private static object Value(Type type, string text)
    {
        if (type == typeof(string)) return text;
        if (type == typeof(bool)) return bool.Parse(text);
        if (type == typeof(int)) return int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        if (type.IsEnum) return Enum.Parse(type, text, ignoreCase: true);
        if (type == typeof(IList<string>)) return text.Split(',').Select(one => one.Trim()).Where(one => one.Length > 0).ToList();
        throw new NotSupportedException();
    }
}
