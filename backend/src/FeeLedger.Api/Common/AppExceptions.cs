namespace FeeLedger.Api.Common;

/// <summary>
/// Base class for every error the API reports on purpose. The global handler turns these into
/// RFC 7807 problem responses; <see cref="Code"/> is a stable machine-readable identifier and
/// the message is written for the cashier who will read it on screen.
/// </summary>
public abstract class AppException(int statusCode, string code, string title, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
    public string Code { get; } = code;
    public string Title { get; } = title;
    public Dictionary<string, object?> Extensions { get; } = [];
}

/// <summary>400 - the request itself is malformed or a field has an unacceptable value.</summary>
public sealed class RequestValidationException(IReadOnlyDictionary<string, string[]> errors)
    : AppException(
        StatusCodes.Status400BadRequest,
        "validation_failed",
        "Invalid input",
        errors.Count == 1 ? errors.Values.First()[0] : "Some fields are invalid. Please correct them and try again.")
{
    public IReadOnlyDictionary<string, string[]> Errors { get; } = errors;
}

/// <summary>404 - the resource named in the URL does not exist.</summary>
public sealed class NotFoundException(string message)
    : AppException(StatusCodes.Status404NotFound, "not_found", "Not found", message);

/// <summary>409 - the request collides with what is already stored (duplicate, already reversed, ...).</summary>
public sealed class ConflictException(string code, string message)
    : AppException(StatusCodes.Status409Conflict, code, "Conflict", message);

/// <summary>422 - well-formed request that breaks a business rule (over-payment, future date, ...).</summary>
public sealed class BusinessRuleException(string code, string message)
    : AppException(StatusCodes.Status422UnprocessableEntity, code, "Not allowed", message);

/// <summary>Collects field errors and throws a single 400 for all of them.</summary>
public sealed class ValidationErrors
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public bool HasErrors => _errors.Count > 0;

    public bool Has(string field) => _errors.ContainsKey(field);

    public void Add(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var list))
        {
            list = [];
            _errors[field] = list;
        }

        list.Add(message);
    }

    public void ThrowIfAny()
    {
        if (HasErrors)
        {
            throw new RequestValidationException(_errors.ToDictionary(e => e.Key, e => e.Value.ToArray()));
        }
    }
}
