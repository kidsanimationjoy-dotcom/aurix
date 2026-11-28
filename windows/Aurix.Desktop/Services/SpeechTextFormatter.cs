using System.Text.RegularExpressions;

namespace Aurix.Desktop.Services;

public static class SpeechTextFormatter
{
    public static string ToSpeakableText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var text = value.Trim();
        var tick = ((char)96).ToString();
        text = Regex.Replace(text, "(?s)" + tick + "{3}.*?" + tick + "{3}", " Code block omitted. ");
        text = Regex.Replace(text, @"\[(?<label>[^\]]+)\]\((?<url>https?://[^)]+)\)", "${label}");
        text = Regex.Replace(text, @"https?://\S+", "link");
        text = Regex.Replace(text, @"(?m)^\s{0,3}#{1,6}\s*", string.Empty);
        text = Regex.Replace(text, @"(?m)^\s*[-*+]\s+", ". ");
        text = Regex.Replace(text, @"(?m)^\s*\d+[.)]\s+", ". ");
        text = Regex.Replace(text, @"(?<!\*)\*\*(.*?)\*\*(?!\*)", "$1");
        text = Regex.Replace(text, @"(?<!\*)\*(.*?)\*(?!\*)", "$1");
        text = Regex.Replace(text, "" + tick + "([^"" + tick + ""]+)"" + tick, "$1");
        text = Regex.Replace(text, @"(?m)^\s*\|?[\s:|-]{3,}\|?\s*$", " ");
        text = Regex.Replace(text, @"\s+", " ").Trim();
        return text.Length > 5_000 ? text[..5_000] + ". The rest is shown on screen." : text;
    }
}