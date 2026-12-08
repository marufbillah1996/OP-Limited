using FeeLedger.Api.Common;
using FeeLedger.Api.Contracts;
using FeeLedger.Api.Domain;
using FeeLedger.Api.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FeeLedger.Api.Services;

/// <summary>Reports are always read straight from PostgreSQL - never from a cache.</summary>
public sealed class ReportService(AppDbContext db, TimeProvider clock)
{
    /// <summary>
    /// Daily collection of one branch for one Bangladesh day.
    ///
    ///  * A payment counts on the day of its receivedAt, at the branch that took it.
    ///  * A reversal counts on the day it was done, at the ORIGINAL payment's branch.
    ///
    /// A reversed payment is therefore still listed on its own day, and the reversal shows up as
    /// a separate negative entry on the reversal day. Reversing something later never rewrites a
    /// day that has already been reconciled.
    /// </summary>
    public async Task<CollectionReportDto> GetDailyCollectionAsync(long branchId, string? date, CancellationToken ct)
    {
        DateOnly day;
        if (string.IsNullOrWhiteSpace(date))
        {
            day = BangladeshTime.Today(clock);
        }
        else if (!DateOnly.TryParseExact(date.Trim(), "yyyy-MM-dd", out day))
        {
            var errors = new ValidationErrors();
            errors.Add("date", "Date must be in YYYY-MM-DD format, for example 2026-12-08.");
            errors.ThrowIfAny();
        }

        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId, ct)
            ?? throw new NotFoundException($"Branch #{branchId} was not found.");

        var (startUtc, endUtc) = BangladeshTime.DayRange(day);

        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.BranchId == branchId && p.ReceivedAt >= startUtc && p.ReceivedAt < endUtc)
            .OrderBy(p => p.ReceivedAt).ThenBy(p => p.Id)
            .Select(p => new CollectionPaymentDto(
                p.Id, p.ReceiptNo, p.StudentId, p.Student!.Name, p.Student.Mobile, p.Amount, p.ReceivedAt))
            .ToListAsync(ct);

        var reversals = await db.PaymentReversals.AsNoTracking()
            .Where(r => r.BranchId == branchId && r.ReversedAt >= startUtc && r.ReversedAt < endUtc)
            .OrderBy(r => r.ReversedAt).ThenBy(r => r.Id)
            .Select(r => new CollectionReversalDto(
                r.Id, r.PaymentId, r.Payment!.ReceiptNo, r.StudentId, r.Payment.Student!.Name, r.Amount, r.Reason, r.ReversedAt, r.Payment.ReceivedAt))
            .ToListAsync(ct);

        var totalCollected = payments.Sum(p => p.Amount);
        var totalReversed = reversals.Sum(r => r.Amount);

        return new CollectionReportDto(
            branch.Id,
            branch.Name,
            branch.Code.ToString("D3"),
            day,
            totalCollected,
            totalReversed,
            totalCollected - totalReversed,
            payments.Count,
            reversals.Count,
            payments,
            reversals);
    }

    /// <summary>Bonus: total due of every student admitted at a branch, grouped by program.</summary>
    public async Task<DueReportDto> GetDueReportAsync(long branchId, CancellationToken ct)
    {
        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId, ct)
            ?? throw new NotFoundException($"Branch #{branchId} was not found.");

        var rows = await db.Students.AsNoTracking()
            .Where(s => s.BranchId == branchId)
            .GroupBy(s => new { s.ProgramId, ProgramName = s.Program!.Name })
            .Select(g => new
            {
                g.Key.ProgramId,
                g.Key.ProgramName,
                StudentCount = g.Count(),
                StudentsWithDue = g.Count(s => s.TotalPaid < s.TotalPayable),
                TotalPayable = g.Sum(s => s.TotalPayable),
                TotalPaid = g.Sum(s => s.TotalPaid),
            })
            .ToListAsync(ct);

        var programs = rows
            .Select(r => new ProgramDueDto(r.ProgramId, r.ProgramName, r.StudentCount, r.StudentsWithDue, r.TotalPayable, r.TotalPaid, r.TotalPayable - r.TotalPaid))
            .OrderByDescending(p => p.TotalDue)
            .ThenBy(p => p.ProgramName, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new DueReportDto(
            branch.Id,
            branch.Name,
            programs.Sum(p => p.StudentCount),
            programs.Sum(p => p.StudentsWithDue),
            programs.Sum(p => p.TotalPayable),
            programs.Sum(p => p.TotalPaid),
            programs.Sum(p => p.TotalDue),
            programs);
    }
}
