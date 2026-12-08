namespace FeeLedger.Api.Contracts;

public sealed record BranchDto(long Id, string Name, string Code, DateTimeOffset CreatedAt);

public sealed record CourseDto(long Id, long ProgramId, string Name, long Fee, DateTimeOffset UpdatedAt);

public sealed record ProgramDto(long Id, string Name, DateTimeOffset CreatedAt, IReadOnlyList<CourseDto> Courses);

public sealed record StudentSummaryDto(
    long Id,
    string Name,
    string Mobile,
    long BranchId,
    string BranchName,
    long ProgramId,
    string ProgramName,
    decimal DiscountPercent,
    long TotalFee,
    long TotalDiscount,
    long TotalPayable,
    long TotalPaid,
    long Due,
    DateTimeOffset EnrolledAt);

public sealed record StudentCourseDto(long CourseId, string CourseName, long Fee, long Discount, long Payable);

public sealed record ReversalInfoDto(
    long Id,
    string Reason,
    DateTimeOffset ReversedAt,
    long? ReversedByBranchId,
    string? ReversedByBranchName);

public sealed record PaymentDto(
    long Id,
    string ReceiptNo,
    long StudentId,
    long BranchId,
    string BranchName,
    long Amount,
    DateTimeOffset ReceivedAt,
    DateTimeOffset CreatedAt,
    bool IsReversed,
    ReversalInfoDto? Reversal);

public sealed record StudentDetailDto(
    long Id,
    string Name,
    string Mobile,
    long BranchId,
    string BranchName,
    long ProgramId,
    string ProgramName,
    decimal DiscountPercent,
    long TotalFee,
    long TotalDiscount,
    long TotalPayable,
    long TotalPaid,
    long Due,
    DateTimeOffset EnrolledAt,
    IReadOnlyList<StudentCourseDto> Courses,
    IReadOnlyList<PaymentDto> Payments);

/// <summary>Returned by "receive payment": the receipt plus the student's balance after it.</summary>
public sealed record PaymentReceiptDto(
    long Id,
    string ReceiptNo,
    long StudentId,
    string StudentName,
    long BranchId,
    string BranchName,
    long Amount,
    DateTimeOffset ReceivedAt,
    DateTimeOffset CreatedAt,
    long TotalPayable,
    long TotalPaid,
    long Due);

/// <summary>Returned by "reverse payment": the reversal plus the student's balance after it.</summary>
public sealed record ReversalResultDto(
    long Id,
    long PaymentId,
    string ReceiptNo,
    long StudentId,
    long BranchId,
    long? ReversedByBranchId,
    long Amount,
    string Reason,
    DateTimeOffset ReversedAt,
    long TotalPayable,
    long TotalPaid,
    long Due);

public sealed record CollectionPaymentDto(
    long PaymentId,
    string ReceiptNo,
    long StudentId,
    string StudentName,
    string StudentMobile,
    long Amount,
    DateTimeOffset ReceivedAt);

public sealed record CollectionReversalDto(
    long ReversalId,
    long PaymentId,
    string ReceiptNo,
    long StudentId,
    string StudentName,
    long Amount,
    string Reason,
    DateTimeOffset ReversedAt,
    DateTimeOffset PaymentReceivedAt);

public sealed record CollectionReportDto(
    long BranchId,
    string BranchName,
    string BranchCode,
    DateOnly Date,
    long TotalCollected,
    long TotalReversed,
    long NetCollection,
    int PaymentCount,
    int ReversalCount,
    IReadOnlyList<CollectionPaymentDto> Payments,
    IReadOnlyList<CollectionReversalDto> Reversals);

public sealed record ProgramDueDto(
    long ProgramId,
    string ProgramName,
    int StudentCount,
    int StudentsWithDue,
    long TotalPayable,
    long TotalPaid,
    long TotalDue);

public sealed record DueReportDto(
    long BranchId,
    string BranchName,
    int StudentCount,
    int StudentsWithDue,
    long TotalPayable,
    long TotalPaid,
    long TotalDue,
    IReadOnlyList<ProgramDueDto> Programs);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount);
