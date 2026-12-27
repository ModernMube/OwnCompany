namespace OwnCompany.Worker;

/// <summary>Models pay by the word, so nearly everything has a longest length somewhere.</summary>
internal static class TextCut
{
    /// <summary>The end is only put there if something was really cut off.</summary>
    public static string Cut(this string text, int longest, string end = "...") => text.Length > longest ? text[..longest] + end : text;
}
