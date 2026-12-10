using Microsoft.UI.Xaml.Markup;
using WinScreen.Localization;

namespace WinScreen.SettingsApp;

// {local:T Key=settings.general}: the text from WinScreen's own catalogs, in the language WinScreen speaks.
[MarkupExtensionReturnType(ReturnType = typeof(string))]
public sealed partial class T : MarkupExtension
{
    public string Key { get; set; } = "";

    // A label written for the old window ends in a colon; a card's header has none.
    public bool Label { get; set; }

    protected override object ProvideValue() => Label ? UiText.T(Key).TrimEnd(':', '：') : UiText.T(Key);
}
