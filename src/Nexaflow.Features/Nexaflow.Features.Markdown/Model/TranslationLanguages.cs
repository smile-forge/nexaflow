using System.Globalization;

namespace Nexaflow.Features.Markdown.Model;

/// <summary>The languages a document is offered to be translated into, named in English as the model is asked them; any other may be named.</summary>
public static class TranslationLanguages
{
    /// <summary>The languages offered, in the order they are listed.</summary>
    public static IReadOnlyList<string> Offered { get; } =
    [
        "Arabic", "Chinese (Simplified)", "Chinese (Traditional)", "Dutch", "English", "French", "German", "Greek", "Hebrew",
        "Hindi", "Italian", "Japanese", "Korean", "Polish", "Portuguese", "Brazilian Portuguese", "Russian", "Spanish",
        "Swedish", "Turkish", "Ukrainian", "Vietnamese",
    ];

    /// <summary>The reader's own language, named in English — what a translation is offered into to start with.</summary>
    public static string ReadersOwn() => CultureInfo.GetCultureInfo(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName).EnglishName;
}
