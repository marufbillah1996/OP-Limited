using FeeLedger.Api.Common;
using FeeLedger.Api.Contracts;
using FeeLedger.Api.Domain;
using FeeLedger.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FeeLedger.Api.Services;

/// <summary>Admission, the student list and the full account of one student.</summary>
public sealed class StudentService(AppDbContext db, TimeProvider clock, ILogger<StudentService> logger)
{
    public const int DefaultPageSize = 50;
    public const int MaxPageSize = 200;

    public async Task<IdempotentResult<StudentDetailDto>> AdmitAsync(AdmitStudentRequest request, Guid? idempotencyKey, CancellationToken ct)
    {
        var errors = new ValidationErrors();

        var name = TextRules.Clean(request.Name);
        if (name.Length == 0)
        {
            errors.Add("name", "Student name is required.");
        }
        else if (name.Length is < 2 or > 100)
        {
            errors.Add("name", "Student name must be between 2 and 100 characters.");
        }

        if (string.IsNullOrWhiteSpace(request.Mobile))
        {
            errors.Add("mobile", "Mobile number is required.");
        }
        else if (!TextRules.TryNormalizeMobile(request.Mobile, out _))
        {
            errors.Add("mobile", "Enter a valid 11-digit mobile number, for example 01712345678.");
        }

        if (request.BranchId is null)
        {
            errors.Add("branchId", "Select the branch where the student is being admitted.");
        }

        if (request.ProgramId is null)
        {
            errors.Add("programId", "Select a program.");
        }

        var courseIds = (request.CourseIds ?? []).Distinct().ToList();
        if (courseIds.Count == 0)
        {
            errors.Add("courseIds", "Select at least one course.");
        }

        var discountPercent = request.DiscountPercent ?? 0m;
        if (!DiscountCalculator.TryToBasisPoints(discountPercent, out var basisPoints))
        {
            errors.Add("discountPercent", "Discount must be between 0 and 100 with at most 2 decimal places.");
        }

        errors.ThrowIfAny();

        TextRules.TryNormalizeMobile(request.Mobile, out var mobile);
        var branchId = request.BranchId!.Value;
        var programId = request.ProgramId!.Value;

        if (idempotencyKey is { } key)
        {
            var replay = await ReplayAdmissionAsync(key, mobile, programId, ct);
            if (replay is not null)
            {
                return replay;
            }
        }

        if (!await db.Branches.AnyAsync(b => b.Id == branchId, ct))
        {
            throw new BusinessRuleException("branch_not_found", "The selected branch does not exist. Please pick the branch again.");
        }

        if (!await db.Programs.AnyAsync(p => p.Id == programId, ct))
        {
            throw new BusinessRuleException("program_not_found", "The selected program does not exist. Please pick the program again.");
        }

        // Fees come straight from PostgreSQL - never from the Redis catalogue cache - because this
        // snapshot is what the student will owe for good.
        var courses = await db.Courses.AsNoTracking()
            .Where(c => c.ProgramId == programId && courseIds.Contains(c.Id))
            .OrderBy(c => c.Id)
            .ToListAsync(ct);

        if (courses.Count != courseIds.Count)
        {
            throw new BusinessRuleException("course_not_in_program", "One or more selected courses do not belong to the selected program.");
        }

        var breakdown = DiscountCalculator.Calculate(courses.Select(c => (c.Id, c.Name, c.Fee)).ToList(), basisPoints);

        var student = new Student
        {
            Name = name,
            Mobile = mobile,
            BranchId = branchId,
            ProgramId = programId,
            DiscountPercent = discountPercent,
            TotalFee = breakdown.TotalFee,
            TotalDiscount = breakdown.TotalDiscount,
            TotalPayable = breakdown.TotalPayable,
            TotalPaid = 0,
            EnrolledAt = clock.GetUtcNow(),
            IdempotencyKey = idempotencyKey,
            Courses = breakdown.Lines.Select(l => new StudentCourse
            {
                CourseId = l.CourseId,
                CourseName = l.CourseName,
                Fee = l.Fee,
                Discount = l.Discount,
                Payable = l.Payable,
            }).ToList(),
        };
        db.Students.Add(student);

        try
        {
            // One SaveChanges = one transaction: the student and all course lines are saved together or not at all.
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation(DbNames.UxStudentsIdempotencyKey) && idempotencyKey is not null)
        {
            // The same request arrived twice at the same instant; the other one won.
            db.ChangeTracker.Clear();
            return await ReplayAdmissionAsync(idempotencyKey.Value, mobile, programId, ct)
                ?? throw new ConflictException("duplicate_request", "This admission is already being saved. Please refresh the student list.");
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation(DbNames.UxStudentsMobileProgram))
        {
            db.ChangeTracker.Clear();
            var existingId = await db.Students.Where(s => s.Mobile == mobile && s.ProgramId == programId).Select(s => s.Id).FirstOrDefaultAsync(ct);
            var conflict = new ConflictException("student_already_admitted",
                $"Mobile {mobile} is already admitted to this program (student #{existingId}).");
            conflict.Extensions["studentId"] = existingId;
            throw conflict;
        }

        logger.LogInformation("Student {StudentId} admitted to program {ProgramId} at branch {BranchId}: fee {TotalFee}, discount {TotalDiscount}, payable {TotalPayable}",
            student.Id, programId, branchId, student.TotalFee, student.TotalDiscount, student.TotalPayable);

        return new IdempotentResult<StudentDetailDto>(await GetAsync(student.Id, ct), Replayed: false);
    }

    public async Task<PagedResult<StudentSummaryDto>> ListAsync(string? search, int page, int pageSize, CancellationToken ct)
    {
        var errors = new ValidationErrors();
        if (page < 1)
        {
            errors.Add("page", "Page must be 1 or more.");
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            errors.Add("pageSize", $"Page size must be between 1 and {MaxPageSize}.");
        }

        errors.ThrowIfAny();

        var query = db.Students.AsNoTracking();

        var term = TextRules.Clean(search);
        if (term.Length > 0)
        {
            // % and _ are wildcards in LIKE; escape them so they are searched for literally.
            var pattern = "%" + term.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
            query = query.Where(s => EF.Functions.ILike(s.Name, pattern, @"\") || EF.Functions.ILike(s.Mobile, pattern, @"\"));
        }

        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(s => s.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(s => new StudentSummaryDto(
                s.Id,
                s.Name,
                s.Mobile,
                s.BranchId,
                s.Branch!.Name,
                s.ProgramId,
                s.Program!.Name,
                s.DiscountPercent,
                s.TotalFee,
                s.TotalDiscount,
                s.TotalPayable,
                s.TotalPaid,
                s.TotalPayable - s.TotalPaid,
                s.EnrolledAt))
            .ToListAsync(ct);

        return new PagedResult<StudentSummaryDto>(items, total);
    }

    public async Task<StudentDetailDto> GetAsync(long studentId, CancellationToken ct)
    {
        var student = await db.Students.AsNoTracking()
            .Include(s => s.Branch)
            .Include(s => s.Program)
            .Include(s => s.Courses)
            .FirstOrDefaultAsync(s => s.Id == studentId, ct)
            ?? throw new NotFoundException($"Student #{studentId} was not found.");

        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.StudentId == studentId)
            .OrderByDescending(p => p.Id)
            .Select(p => new PaymentDto(
                p.Id,
                p.ReceiptNo,
                p.StudentId,
                p.BranchId,
                p.Branch!.Name,
                p.Amount,
                p.ReceivedAt,
                p.CreatedAt,
                p.Reversal != null,
                p.Reversal == null
                    ? null
                    : new ReversalInfoDto(
                        p.Reversal.Id,
                        p.Reversal.Reason,
                        p.Reversal.ReversedAt,
                        p.Reversal.ReversedByBranchId,
                        p.Reversal.ReversedByBranch == null ? null : p.Reversal.ReversedByBranch.Name)))
            .ToListAsync(ct);

        return new StudentDetailDto(
            student.Id,
            student.Name,
            student.Mobile,
            student.BranchId,
            student.Branch!.Name,
            student.ProgramId,
            student.Program!.Name,
            student.DiscountPercent,
            student.TotalFee,
            student.TotalDiscount,
            student.TotalPayable,
            student.TotalPaid,
            student.Due,
            student.EnrolledAt,
            student.Courses.OrderBy(c => c.CourseId)
                .Select(c => new StudentCourseDto(c.CourseId, c.CourseName, c.Fee, c.Discount, c.Payable))
                .ToList(),
            payments);
    }

    private async Task<IdempotentResult<StudentDetailDto>?> ReplayAdmissionAsync(Guid key, string mobile, long programId, CancellationToken ct)
    {
        var existing = await db.Students.AsNoTracking()
            .Where(s => s.IdempotencyKey == key)
            .Select(s => new { s.Id, s.Mobile, s.ProgramId })
            .FirstOrDefaultAsync(ct);

        if (existing is null)
        {
            return null;
        }

        if (existing.Mobile != mobile || existing.ProgramId != programId)
        {
            throw new BusinessRuleException("idempotency_key_reused",
                "This request key was already used for a different admission. Please reload the page and try again.");
        }

        return new IdempotentResult<StudentDetailDto>(await GetAsync(existing.Id, ct), Replayed: true);
    }
}
