using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using FeeLedger.Api.Domain;

namespace FeeLedger.Api.Common;

/// <summary>
/// Reading: an ISO-8601 value with an offset ("...Z", "...+06:00") is taken as that exact instant.
/// A value WITHOUT an offset is read as Bangladesh wall-clock time - never as the server's local
/// time, which is what the default converter would do.
/// Writing: instants are always written with the Bangladesh offset (+06:00).
/// </summary>
public sealed partial class BangladeshDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("A date-time must be an ISO-8601 string.");
        }

        if (!TryParse(reader.GetString(), out var value))
        {
            throw new JsonException("A date-time must look like 2026-12-08T14:30:00+06:00.");
        }

        return value;
    }

    public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
        writer.WriteStringValue(BangladeshTime.ToLocal(value).ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture));

    public static bool TryParse(string? text, out DateTimeOffset value)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var match = Iso8601().Match(text.Trim());
        if (!match.Success)
        {
            return false;
        }

        if (match.Groups["offset"].Success)
        {
            if (!DateTimeOffset.TryParse(match.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var withOffset))
            {
                return false;
            }

            value = withOffset.ToUniversalTime();
            return true;
        }

        if (!DateTime.TryParse(match.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var wallClock))
        {
            return false;
        }

        value = BangladeshTime.FromLocal(wallClock);
        return true;
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}([T ]\d{2}:\d{2}(:\d{2}(\.\d{1,7})?)?)?(?<offset>Z|[+-]\d{2}:\d{2})?$", RegexOptions.IgnoreCase)]
    private static partial Regex Iso8601();
}
