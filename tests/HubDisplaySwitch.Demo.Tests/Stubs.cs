// Stand-in for the one kit type the linked setup model needs: its display description goes through the
// interface text, which these scenarios read only in English. Same-named type in the same namespace, so
// the production file compiles here unchanged (IDE0130 is off for this file).
#pragma warning disable IDE0130

namespace WinUIAppKit.Localization;

/// <summary>Interface text: English only. Keys are the English text, as in the app's catalogs.</summary>
public static class UiText
{
    public static string Get(string key) => key;

    public static string Format(string key, params (string Name, object? Value)[] values)
    {
        string text = key;
        foreach (var (name, value) in values)
        {
            text = text.Replace("{{" + name + "}}", value?.ToString() ?? "");
        }

        return text;
    }
}
