using FeeLedger.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace FeeLedger.Api.Infrastructure.Persistence;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Branch> Branches => Set<Branch>();
    public DbSet<ReceiptCounter> ReceiptCounters => Set<ReceiptCounter>();
    public DbSet<TrainingProgram> Programs => Set<TrainingProgram>();
    public DbSet<Course> Courses => Set<Course>();
    public DbSet<CourseFeeChange> CourseFeeChanges => Set<CourseFeeChange>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<StudentCourse> StudentCourses => Set<StudentCourse>();
    public DbSet<Payment> Payments => Set<Payment>();
    public DbSet<PaymentReversal> PaymentReversals => Set<PaymentReversal>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Trigram indexes keep "name or mobile contains ..." searches fast as the student table grows.
        modelBuilder.HasPostgresExtension("pg_trgm");

        // Branch codes only need to be unique, not gapless, so a plain sequence is fine here.
        modelBuilder.HasSequence<int>(DbNames.BranchCodeSequence)
            .StartsAt(ReceiptNumber.MinBranchCode)
            .IncrementsBy(1)
            .HasMin(ReceiptNumber.MinBranchCode)
            .HasMax(ReceiptNumber.MaxBranchCode);

        modelBuilder.Entity<Branch>(e =>
        {
            e.ToTable("branches", t => t.HasCheckConstraint("ck_branches_code", "code BETWEEN 101 AND 999"));
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.NormalizedName).HasMaxLength(100);
            e.Property(x => x.Code).HasDefaultValueSql($"nextval('{DbNames.BranchCodeSequence}')");
            e.HasIndex(x => x.NormalizedName).IsUnique().HasDatabaseName(DbNames.UxBranchesName);
            e.HasIndex(x => x.Code).IsUnique().HasDatabaseName("ux_branches_code");
            e.HasOne(x => x.ReceiptCounter)
                .WithOne()
                .HasForeignKey<ReceiptCounter>(c => c.BranchId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<ReceiptCounter>(e =>
        {
            e.ToTable("receipt_counters", t => t.HasCheckConstraint("ck_receipt_counters_range", "last_seq BETWEEN 0 AND 9999999"));
            e.HasKey(x => x.BranchId);
            e.Property(x => x.BranchId).ValueGeneratedNever();
        });

        modelBuilder.Entity<TrainingProgram>(e =>
        {
            e.ToTable("programs");
            e.Property(x => x.Name).HasMaxLength(150);
            e.Property(x => x.NormalizedName).HasMaxLength(150);
            e.HasIndex(x => x.NormalizedName).IsUnique().HasDatabaseName(DbNames.UxProgramsName);
            e.HasMany(x => x.Courses)
                .WithOne(c => c.Program)
                .HasForeignKey(c => c.ProgramId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Course>(e =>
        {
            e.ToTable("courses", t => t.HasCheckConstraint("ck_courses_fee", "fee > 0"));
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.NormalizedName).HasMaxLength(100);
            e.HasIndex(x => new { x.ProgramId, x.NormalizedName }).IsUnique().HasDatabaseName("ux_courses_program_name");
        });

        modelBuilder.Entity<CourseFeeChange>(e =>
        {
            e.ToTable("course_fee_changes");
            e.HasIndex(x => x.CourseId);
            e.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Student>(e =>
        {
            e.ToTable("students", t =>
            {
                t.HasCheckConstraint("ck_students_discount_percent", "discount_percent >= 0 AND discount_percent <= 100");
                t.HasCheckConstraint("ck_students_totals", "total_fee >= 0 AND total_discount >= 0 AND total_payable = total_fee - total_discount AND total_payable >= 0");

                // Last line of defence: even a bug in the application cannot push "paid" past "payable".
                t.HasCheckConstraint(DbNames.CkStudentsPaidRange, "total_paid >= 0 AND total_paid <= total_payable");
            });
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Mobile).HasMaxLength(11);
            e.Property(x => x.DiscountPercent).HasPrecision(5, 2);
            e.Ignore(x => x.Due);

            e.HasIndex(x => new { x.Mobile, x.ProgramId }).IsUnique().HasDatabaseName(DbNames.UxStudentsMobileProgram);
            e.HasIndex(x => x.IdempotencyKey).IsUnique().HasDatabaseName(DbNames.UxStudentsIdempotencyKey);
            e.HasIndex(x => x.Name).HasMethod("gin").HasOperators("gin_trgm_ops").HasDatabaseName("ix_students_name_trgm");
            e.HasIndex(x => x.Mobile).HasMethod("gin").HasOperators("gin_trgm_ops").HasDatabaseName("ix_students_mobile_trgm");
            e.HasIndex(x => new { x.BranchId, x.ProgramId }).HasDatabaseName("ix_students_branch_program");

            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Program).WithMany().HasForeignKey(x => x.ProgramId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Courses).WithOne().HasForeignKey(c => c.StudentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<StudentCourse>(e =>
        {
            e.ToTable("student_courses", t => t.HasCheckConstraint("ck_student_courses_amounts", "fee > 0 AND discount >= 0 AND discount <= fee AND payable = fee - discount"));
            e.HasKey(x => new { x.StudentId, x.CourseId });
            e.Property(x => x.CourseName).HasMaxLength(100);
            e.HasOne<Course>().WithMany().HasForeignKey(x => x.CourseId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<Payment>(e =>
        {
            e.ToTable("payments", t =>
            {
                t.HasCheckConstraint("ck_payments_amount", "amount > 0");
                t.HasCheckConstraint("ck_payments_receipt_seq", "receipt_seq BETWEEN 1 AND 9999999");
                t.HasCheckConstraint("ck_payments_receipt_no", "receipt_no ~ '^[0-9]{10}$'");
            });
            e.Property(x => x.ReceiptNo).HasMaxLength(10);

            // Two independent guarantees that a receipt number can never be issued twice.
            e.HasIndex(x => x.ReceiptNo).IsUnique().HasDatabaseName("ux_payments_receipt_no");
            e.HasIndex(x => new { x.BranchId, x.ReceiptSeq }).IsUnique().HasDatabaseName("ux_payments_branch_seq");

            e.HasIndex(x => x.IdempotencyKey).IsUnique().HasDatabaseName(DbNames.UxPaymentsIdempotencyKey);
            e.HasIndex(x => new { x.BranchId, x.ReceivedAt }).HasDatabaseName("ix_payments_branch_received_at");
            e.HasIndex(x => x.StudentId).HasDatabaseName("ix_payments_student");

            e.HasOne(x => x.Student).WithMany(s => s.Payments).HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Reversal).WithOne(r => r.Payment).HasForeignKey<PaymentReversal>(r => r.PaymentId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<PaymentReversal>(e =>
        {
            e.ToTable("payment_reversals", t => t.HasCheckConstraint("ck_payment_reversals_amount", "amount > 0"));
            e.Property(x => x.Reason).HasMaxLength(500);

            // "A payment can be reversed only once" enforced by the database itself.
            e.HasIndex(x => x.PaymentId).IsUnique().HasDatabaseName(DbNames.UxReversalsPayment);
            e.HasIndex(x => x.IdempotencyKey).IsUnique().HasDatabaseName(DbNames.UxReversalsIdempotencyKey);
            e.HasIndex(x => new { x.BranchId, x.ReversedAt }).HasDatabaseName("ix_payment_reversals_branch_reversed_at");
            e.HasIndex(x => x.StudentId).HasDatabaseName("ix_payment_reversals_student");

            e.HasOne<Student>().WithMany().HasForeignKey(x => x.StudentId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.ReversedByBranch).WithMany().HasForeignKey(x => x.ReversedByBranchId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}

/// <summary>Names the application needs when it reads a database error.</summary>
public static class DbNames
{
    public const string BranchCodeSequence = "branch_code_seq";
    public const string UxBranchesName = "ux_branches_name";
    public const string UxProgramsName = "ux_programs_name";
    public const string UxStudentsMobileProgram = "ux_students_mobile_program";
    public const string UxStudentsIdempotencyKey = "ux_students_idempotency_key";
    public const string UxPaymentsIdempotencyKey = "ux_payments_idempotency_key";
    public const string UxReversalsPayment = "ux_payment_reversals_payment_id";
    public const string UxReversalsIdempotencyKey = "ux_payment_reversals_idempotency_key";
    public const string CkStudentsPaidRange = "ck_students_paid_range";
}
