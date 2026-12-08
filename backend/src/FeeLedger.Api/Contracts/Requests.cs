namespace FeeLedger.Api.Contracts;

// Every property is nullable on purpose: a missing field then reaches our own validation,
// which answers with a clear per-field message instead of a framework error.

public sealed record CreateBranchRequest(string? Name);

public sealed record CourseInput(string? Name, long? Fee);

public sealed record CreateProgramRequest(string? Name, List<CourseInput>? Courses);

public sealed record UpdateCourseRequest(long? Fee);

public sealed record AdmitStudentRequest(
    string? Name,
    string? Mobile,
    long? BranchId,
    long? ProgramId,
    List<long>? CourseIds,
    decimal? DiscountPercent);

/// <param name="Amount">Whole taka, greater than zero.</param>
/// <param name="ReceivedAt">Optional. When the cash was taken; defaults to now. A value without an offset is read as Bangladesh time.</param>
/// <param name="BranchId">The branch whose counter is taking the money.</param>
public sealed record ReceivePaymentRequest(long? Amount, DateTimeOffset? ReceivedAt, long? BranchId);

/// <param name="Reason">Why the payment is being reversed. Required.</param>
/// <param name="BranchId">Optional. The branch selected by the person doing the reversal (kept for audit).</param>
public sealed record ReversePaymentRequest(string? Reason, long? BranchId);
