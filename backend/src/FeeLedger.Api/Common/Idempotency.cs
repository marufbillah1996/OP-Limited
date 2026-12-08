namespace FeeLedger.Api.Common;

/// <summary>
/// Result of a write that honours the Idempotency-Key header. <see cref="Replayed"/> is true when
/// the key had already been used and the stored result is being returned instead of doing the
/// work a second time.
/// </summary>
public sealed record IdempotentResult<T>(T Value, bool Replayed);

public static class Idempotency
{
    public const string HeaderName = "Idempotency-Key";
    public const string ReplayedHeaderName = "Idempotent-Replayed";

    /// <summary>
    /// Reads the optional Idempotency-Key header. The UI sends a fresh UUID for every "submit
    /// intent" and re-sends the same one when it retries, so a double click or a retry after a
    /// network error can never create a second payment.
    /// </summary>
    public static Guid? ReadKey(HttpRequest request)
    {
        if (!request.Headers.TryGetValue(HeaderName, out var values) || string.IsNullOrWhiteSpace(values.ToString()))
        {
            return null;
        }

        if (!Guid.TryParse(values.ToString().Trim(), out var key) || key == Guid.Empty)
        {
            var errors = new ValidationErrors();
            errors.Add("Idempotency-Key", "The Idempotency-Key header must be a UUID.");
            errors.ThrowIfAny();
        }

        return key;
    }
}
