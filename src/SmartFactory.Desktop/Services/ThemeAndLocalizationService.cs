using System.Windows;

namespace SmartFactory.Desktop.Services;

public sealed class ThemeAndLocalizationService
{
    public bool IsDarkTheme { get; private set; } = true;
    public string CurrentLanguage { get; private set; } = "en";

    public void ApplyTheme(bool dark)
    {
        IsDarkTheme = dark;
        var uri = new Uri(
            dark ? "Resources/Themes/DarkTheme.xaml" : "Resources/Themes/LightTheme.xaml",
            UriKind.Relative);

        ReplaceDictionary("Resources/Themes/DarkTheme.xaml", "Resources/Themes/LightTheme.xaml", uri);
    }

    public void ApplyLanguage(string languageCode)
    {
        CurrentLanguage = languageCode.Equals("de", StringComparison.OrdinalIgnoreCase) ? "de" : "en";
        var uri = new Uri(
            CurrentLanguage == "de"
                ? "Resources/Localization/Strings.de.xaml"
                : "Resources/Localization/Strings.en.xaml",
            UriKind.Relative);

        ReplaceDictionary("Resources/Localization/Strings.en.xaml", "Resources/Localization/Strings.de.xaml", uri);
    }

    private static void ReplaceDictionary(string matchA, string matchB, Uri replacement)
    {
        var dictionaries = System.Windows.Application.Current.Resources.MergedDictionaries;
        var existing = dictionaries.FirstOrDefault(d =>
            d.Source is not null &&
            (d.Source.OriginalString.EndsWith(matchA, StringComparison.OrdinalIgnoreCase) ||
             d.Source.OriginalString.EndsWith(matchB, StringComparison.OrdinalIgnoreCase)));

        var newDict = new ResourceDictionary { Source = replacement };
        if (existing is not null)
        {
            var idx = dictionaries.IndexOf(existing);
            dictionaries[idx] = newDict;
        }
        else
        {
            dictionaries.Insert(0, newDict);
        }
    }
}
