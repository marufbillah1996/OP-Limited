using FeeLedger.Api.Common;
using FeeLedger.Api.Contracts;
using FeeLedger.Api.Domain;
using FeeLedger.Api.Infrastructure.Persistence;
using FeeLedger.Api.Infrastructure.Redis;
using Microsoft.EntityFrameworkCore;

namespace FeeLedger.Api.Services;

/// <summary>Admin set-up: branches, programs, courses and course fees.</summary>
public sealed class CatalogService(AppDbContext db, ICatalogCache cache, TimeProvider clock, ILogger<CatalogService> logger)
{
    public const long MaxCourseFee = 10_000_000;
    private const int MaxCoursesPerProgram = 50;

    // ---------- Branches ----------

    public async Task<BranchDto> CreateBranchAsync(CreateBranchRequest request, CancellationToken ct)
    {
        var name = TextRules.Clean(request.Name);
        var errors = new ValidationErrors();
        if (name.Length == 0)
        {
            errors.Add("name", "Branch name is required.");
        }
        else if (name.Length is < 2 or > 100)
        {
            errors.Add("name", "Branch name must be between 2 and 100 characters.");
        }

        errors.ThrowIfAny();

        var branch = new Branch
        {
            Name = name,
            NormalizedName = TextRules.NormalizeKey(name),
            CreatedAt = clock.GetUtcNow(),
            // The receipt counter is born with the branch, in the same transaction.
            ReceiptCounter = new ReceiptCounter { LastSeq = 0 },
        };
        db.Branches.Add(branch);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation(DbNames.UxBranchesName))
        {
            throw new ConflictException("branch_name_taken", $"A branch named \"{name}\" already exists.");
        }
        catch (DbUpdateException ex) when (ex.IsSequenceExhausted())
        {
            throw new ConflictException("branch_limit_reached", "No more branches can be created: all three-digit branch codes (101-999) are in use.");
        }

        await cache.RemoveAsync(RedisKeys.Branches);
        logger.LogInformation("Branch {BranchId} \"{Name}\" created with code {Code}", branch.Id, branch.Name, branch.Code);
        return ToDto(branch);
    }

    public async Task<IReadOnlyList<BranchDto>> ListBranchesAsync(CancellationToken ct)
    {
        var cached = await cache.GetAsync<List<BranchDto>>(RedisKeys.Branches);
        if (cached is not null)
        {
            return cached;
        }

        var branches = await db.Branches.AsNoTracking().OrderBy(b => b.Code).ToListAsync(ct);
        var result = branches.Select(ToDto).ToList();
        await cache.SetAsync(RedisKeys.Branches, result);
        return result;
    }

    // ---------- Programs and courses ----------

    public async Task<ProgramDto> CreateProgramAsync(CreateProgramRequest request, CancellationToken ct)
    {
        var name = TextRules.Clean(request.Name);
        var errors = new ValidationErrors();
        if (name.Length == 0)
        {
            errors.Add("name", "Program name is required.");
        }
        else if (name.Length is < 2 or > 150)
        {
            errors.Add("name", "Program name must be between 2 and 150 characters.");
        }

        var inputs = request.Courses ?? [];
        if (inputs.Count == 0)
        {
            errors.Add("courses", "Add at least one course to the program.");
        }
        else if (inputs.Count > MaxCoursesPerProgram)
        {
            errors.Add("courses", $"A program can have at most {MaxCoursesPerProgram} courses.");
        }

        var now = clock.GetUtcNow();
        var courses = new List<Course>();
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < inputs.Count; i++)
        {
            var courseName = TextRules.Clean(inputs[i]?.Name);
            var fee = inputs[i]?.Fee;

            if (courseName.Length == 0)
            {
                errors.Add($"courses[{i}].name", "Course name is required.");
            }
            else if (courseName.Length > 100)
            {
                errors.Add($"courses[{i}].name", "Course name must be at most 100 characters.");
            }
            else if (!seenNames.Add(TextRules.NormalizeKey(courseName)))
            {
                errors.Add($"courses[{i}].name", $"Course \"{courseName}\" is listed more than once.");
            }

            var feeError = ValidateFee(fee);
            if (feeError is not null)
            {
                errors.Add($"courses[{i}].fee", feeError);
            }

            courses.Add(new Course
            {
                Name = courseName,
                NormalizedName = TextRules.NormalizeKey(courseName),
                Fee = fee ?? 0,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        errors.ThrowIfAny();

        var program = new TrainingProgram
        {
            Name = name,
            NormalizedName = TextRules.NormalizeKey(name),
            CreatedAt = now,
            Courses = courses,
        };
        db.Programs.Add(program);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation(DbNames.UxProgramsName))
        {
            throw new ConflictException("program_name_taken", $"A program named \"{name}\" already exists.");
        }

        await cache.RemoveAsync(RedisKeys.Programs);
        logger.LogInformation("Program {ProgramId} \"{Name}\" created with {CourseCount} course(s)", program.Id, program.Name, courses.Count);
        return ToDto(program);
    }

    public async Task<IReadOnlyList<ProgramDto>> ListProgramsAsync(CancellationToken ct)
    {
        var cached = await cache.GetAsync<List<ProgramDto>>(RedisKeys.Programs);
        if (cached is not null)
        {
            return cached;
        }

        var programs = await db.Programs.AsNoTracking()
            .Include(p => p.Courses)
            .OrderByDescending(p => p.Id)
            .ToListAsync(ct);

        var result = programs.Select(ToDto).ToList();
        await cache.SetAsync(RedisKeys.Programs, result);
        return result;
    }

    /// <summary>
    /// Changes the CURRENT fee of a course. Students already admitted are untouched because
    /// their fees were copied into student_courses on admission day.
    /// </summary>
    public async Task<CourseDto> UpdateCourseFeeAsync(long courseId, UpdateCourseRequest request, CancellationToken ct)
    {
        var errors = new ValidationErrors();
        var feeError = ValidateFee(request.Fee);
        if (feeError is not null)
        {
            errors.Add("fee", feeError);
        }

        errors.ThrowIfAny();
        var newFee = request.Fee!.Value;

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Row lock so two admins changing the same fee cannot write a wrong "old fee" into the audit trail.
        var course = (await db.Courses
                .FromSql($"SELECT * FROM courses WHERE id = {courseId} FOR UPDATE")
                .ToListAsync(ct))
            .FirstOrDefault()
            ?? throw new NotFoundException($"Course #{courseId} was not found.");

        if (course.Fee != newFee)
        {
            var now = clock.GetUtcNow();
            db.CourseFeeChanges.Add(new CourseFeeChange
            {
                CourseId = course.Id,
                OldFee = course.Fee,
                NewFee = newFee,
                ChangedAt = now,
            });
            logger.LogInformation("Course {CourseId} fee changed from {OldFee} to {NewFee}", course.Id, course.Fee, newFee);
            course.Fee = newFee;
            course.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }

        await tx.CommitAsync(ct);
        await cache.RemoveAsync(RedisKeys.Programs);
        return ToDto(course);
    }

    private static string? ValidateFee(long? fee) => fee switch
    {
        null => "Fee is required.",
        <= 0 => "Fee must be a whole number of taka greater than zero.",
        > MaxCourseFee => $"Fee cannot be more than {MaxCourseFee:N0} taka.",
        _ => null,
    };

    private static BranchDto ToDto(Branch b) => new(b.Id, b.Name, b.Code.ToString("D3"), b.CreatedAt);

    private static CourseDto ToDto(Course c) => new(c.Id, c.ProgramId, c.Name, c.Fee, c.UpdatedAt);

    private static ProgramDto ToDto(TrainingProgram p) =>
        new(p.Id, p.Name, p.CreatedAt, p.Courses.OrderBy(c => c.Id).Select(ToDto).ToList());
}
