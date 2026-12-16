using System.Text;

namespace Chat.App.Core;

public static class SuspiciousWordMatcher
{
    public static string[] Parse(string input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var words = input.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(word => word.Normalize(NormalizationForm.FormC))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        if (words.Length == 0)
        {
            throw new ArgumentException("Informe ao menos uma palavra suspeita.");
        }

        return words;
    }

    public static string? FindMatch(string message, IEnumerable<string> words)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(words);
        return words.FirstOrDefault(word => message.Contains(word, StringComparison.OrdinalIgnoreCase));
    }
}
