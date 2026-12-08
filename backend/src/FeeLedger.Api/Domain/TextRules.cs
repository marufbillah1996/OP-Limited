using System.Text.RegularExpressions;

namespace FeeLedger.Api.Domain;

public static partial class TextRules
{
    /// <summary>Trims and collapses runs of whitespace: "  Web   Dev " becomes "Web Dev".</summary>
    public static string Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? string.Empty : Whitespace().Replace(value.Trim(), " ");

    /// <summary>Key used for case-insensitive uniqueness of names.</summary>
    public static string NormalizeKey(string cleaned) => cleaned.ToLowerInvariant();

    /// <summary>
    /// Accepts a Bangladeshi mobile number written as 017XXXXXXXX, +88017XXXXXXXX or 88017XXXXXXXX
    /// (spaces and hyphens allowed) and returns the canonical 11-digit form.
    /// </summary>
    public static bool TryNormalizeMobile(string? input, out string mobile)
    {
        mobile = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var digits = MobileSeparators().Replace(input.Trim(), string.Empty);
        if (digits.StartsWith("+88", StringComparison.Ordinal))
        {
            digits = digits[3..];
        }
        else if (digits.Length == 13 && digits.StartsWith("88", StringComparison.Ordinal))
        {
            digits = digits[2..];
        }

        if (!BangladeshMobile().IsMatch(digits))
        {
            return false;
        }

        mobile = digits;
        return true;
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"[\s\-]")]
    private static partial Regex MobileSeparators();

    [GeneratedRegex(@"^01\d{9}$")]
    private static partial Regex BangladeshMobile();
}
