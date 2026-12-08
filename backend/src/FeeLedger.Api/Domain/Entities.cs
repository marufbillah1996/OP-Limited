namespace FeeLedger.Api.Domain;

public sealed class Branch
{
    public long Id { get; set; }
    public required string Name { get; set; }
    public required string NormalizedName { get; set; }

    /// <summary>Three-digit code (101-999) given by the database; it is the prefix of every receipt number.</summary>
    public int Code { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public ReceiptCounter? ReceiptCounter { get; set; }
}

/// <summary>
/// One row per branch holding the last receipt serial handed out. It is only ever touched
/// inside the payment transaction, which is what makes the serial gapless.
/// </summary>
public sealed class ReceiptCounter
{
    public long BranchId { get; set; }
    public long LastSeq { get; set; }
}

/// <summary>A program such as "Web Development - Spring 2027 Batch". (Named to avoid clashing with Program.cs.)</summary>
public sealed class TrainingProgram
{
    public long Id { get; set; }
    public required string Name { get; set; }
    public required string NormalizedName { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public List<Course> Courses { get; set; } = [];
}

public sealed class Course
{
    public long Id { get; set; }
    public long ProgramId { get; set; }
    public required string Name { get; set; }
    public required string NormalizedName { get; set; }

    /// <summary>The CURRENT fee. Students keep their own copy from the day they were admitted.</summary>
    public long Fee { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public TrainingProgram? Program { get; set; }
}

/// <summary>Audit trail of fee changes.</summary>
public sealed class CourseFeeChange
{
    public long Id { get; set; }
    public long CourseId { get; set; }
    public long OldFee { get; set; }
    public long NewFee { get; set; }
    public DateTimeOffset ChangedAt { get; set; }
}

/// <summary>
/// One admission: a person admitted to one program at one branch. The money columns are a
/// snapshot taken at admission, so later fee changes never reach them.
/// </summary>
public sealed class Student
{
    public long Id { get; set; }
    public required string Name { get; set; }
    public required string Mobile { get; set; }
    public long BranchId { get; set; }
    public long ProgramId { get; set; }
    public decimal DiscountPercent { get; set; }
    public long TotalFee { get; set; }
    public long TotalDiscount { get; set; }
    public long TotalPayable { get; set; }

    /// <summary>
    /// Sum of all payments that have not been reversed. Maintained in the same transaction as
    /// every payment and reversal while the student row is locked.
    /// </summary>
    public long TotalPaid { get; set; }

    public DateTimeOffset EnrolledAt { get; set; }
    public Guid? IdempotencyKey { get; set; }

    public Branch? Branch { get; set; }
    public TrainingProgram? Program { get; set; }
    public List<StudentCourse> Courses { get; set; } = [];
    public List<Payment> Payments { get; set; } = [];

    public long Due => TotalPayable - TotalPaid;
}

/// <summary>Per-course fee snapshot of an admission.</summary>
public sealed class StudentCourse
{
    public long StudentId { get; set; }
    public long CourseId { get; set; }
    public required string CourseName { get; set; }
    public long Fee { get; set; }
    public long Discount { get; set; }
    public long Payable { get; set; }
}

/// <summary>Insert-only. A database trigger rejects UPDATE and DELETE.</summary>
public sealed class Payment
{
    public long Id { get; set; }
    public long StudentId { get; set; }

    /// <summary>The branch whose counter took the money.</summary>
    public long BranchId { get; set; }

    public long ReceiptSeq { get; set; }
    public required string ReceiptNo { get; set; }
    public long Amount { get; set; }

    /// <summary>When the cash changed hands. Decides the collection-report day.</summary>
    public DateTimeOffset ReceivedAt { get; set; }

    /// <summary>When the row was written. Audit only.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    public Guid? IdempotencyKey { get; set; }

    public Student? Student { get; set; }
    public Branch? Branch { get; set; }
    public PaymentReversal? Reversal { get; set; }
}

/// <summary>Insert-only. At most one per payment (unique index on payment_id).</summary>
public sealed class PaymentReversal
{
    public long Id { get; set; }
    public long PaymentId { get; set; }
    public long StudentId { get; set; }

    /// <summary>Copy of the ORIGINAL payment's branch: the reversal is reported against that branch.</summary>
    public long BranchId { get; set; }

    /// <summary>The branch selected by the person who did the reversal. Audit only.</summary>
    public long? ReversedByBranchId { get; set; }

    public long Amount { get; set; }
    public required string Reason { get; set; }
    public DateTimeOffset ReversedAt { get; set; }
    public Guid? IdempotencyKey { get; set; }

    public Payment? Payment { get; set; }
    public Branch? Branch { get; set; }
    public Branch? ReversedByBranch { get; set; }
}
