using FeeLedger.Api.Common;
using FeeLedger.Api.Contracts;
using FeeLedger.Api.Domain;
using FeeLedger.Api.Infrastructure.Persistence;
using FeeLedger.Api.Infrastructure.Redis;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace FeeLedger.Api.Services;

/// <summary>
/// The two operations that move money: receiving a payment and reversing one.
///
/// Both follow the same shape, and the order of the steps is what makes them safe:
///   1. validate the input (no locks held yet);
///   2. pass the per-student Redis gate (queues requests for the same student across instances);
///   3. open a PostgreSQL transaction and lock the student row with SELECT ... FOR UPDATE -
///      from here on nobody else, on any instance, can change this student's money;
///   4. check the rule (due / not already reversed) against that locked, up-to-date row;
///   5. write, then commit. Anything that fails before the commit rolls back completely.
/// </summary>
public sealed class PaymentService(AppDbContext db, IStudentLock studentLock, TimeProvider clock, ILogger<PaymentService> logger)
{
    public const long MaxAmount = 1_000_000_000;

    public async Task<IdempotentResult<PaymentReceiptDto>> ReceiveAsync(
        long studentId, ReceivePaymentRequest request, Guid? idempotencyKey, CancellationToken ct)
    {
        var errors = new ValidationErrors();
        switch (request.Amount)
        {
            case null:
                errors.Add("amount", "Amount is required.");
                break;
            case <= 0:
                errors.Add("amount", "Amount must be a whole number of taka greater than zero.");
                break;
            case > MaxAmount:
                errors.Add("amount", "Amount is too large.");
                break;
        }

        if (request.BranchId is null)
        {
            errors.Add("branchId", "Select the branch that is receiving this payment.");
        }

        errors.ThrowIfAny();

        var amount = request.Amount!.Value;
        var branchId = request.BranchId!.Value;
        var now = clock.GetUtcNow();
        var receivedAt = (request.ReceivedAt ?? now).ToUniversalTime();

        if (receivedAt > now)
        {
            throw new BusinessRuleException("received_at_in_future",
                "The time of receipt cannot be in the future. Leave it empty to use the current time.");
        }

        var branch = await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId, ct)
            ?? throw new BusinessRuleException("branch_not_found", "The selected branch does not exist. Please pick your branch again.");

        await using var gate = await studentLock.AcquireAsync(studentId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var student = await LockStudentAsync(studentId, ct)
            ?? throw new NotFoundException($"Student #{studentId} was not found.");

        if (idempotencyKey is { } key)
        {
            // Checked under the student lock, so a duplicate that arrives while the first request
            // is still running waits above and then lands here.
            var existing = await db.Payments.AsNoTracking()
                .Include(p => p.Branch)
                .FirstOrDefaultAsync(p => p.IdempotencyKey == key, ct);

            if (existing is not null)
            {
                if (existing.StudentId != studentId || existing.Amount != amount || existing.BranchId != branchId)
                {
                    throw IdempotencyKeyReused();
                }

                return new IdempotentResult<PaymentReceiptDto>(ToReceipt(existing, existing.Branch!, student), Replayed: true);
            }
        }

        var due = student.TotalPayable - student.TotalPaid;
        if (amount > due)
        {
            var rejection = new BusinessRuleException("amount_exceeds_due", due == 0
                ? "This student has no due left, so no payment can be received."
                : $"Amount {amount:N0} is more than the current due of {due:N0} taka. You can receive at most {due:N0}.");
            rejection.Extensions["due"] = due;
            throw rejection;
        }

        // Taken as late as possible: every check has passed, so the only thing left that can fail
        // is the commit itself - and then the counter rolls back together with the payment.
        var sequence = await NextReceiptSequenceAsync(branch.Id, ct);

        var payment = new Payment
        {
            StudentId = student.Id,
            BranchId = branch.Id,
            ReceiptSeq = sequence,
            ReceiptNo = ReceiptNumber.Format(branch.Code, sequence),
            Amount = amount,
            ReceivedAt = receivedAt,
            CreatedAt = now,
            IdempotencyKey = idempotencyKey,
        };
        db.Payments.Add(payment);
        student.TotalPaid += amount;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation(DbNames.UxPaymentsIdempotencyKey))
        {
            // Same key used at the same moment for a different student.
            throw IdempotencyKeyReused();
        }

        await tx.CommitAsync(ct);

        logger.LogInformation("Payment {PaymentId} receipt {ReceiptNo}: {Amount} taka from student {StudentId} at branch {BranchId}; due now {Due}",
            payment.Id, payment.ReceiptNo, amount, student.Id, branch.Id, student.Due);

        return new IdempotentResult<PaymentReceiptDto>(ToReceipt(payment, branch, student), Replayed: false);
    }

    public async Task<IdempotentResult<ReversalResultDto>> ReverseAsync(
        long paymentId, ReversePaymentRequest request, Guid? idempotencyKey, CancellationToken ct)
    {
        var reason = TextRules.Clean(request.Reason);
        var errors = new ValidationErrors();
        if (reason.Length == 0)
        {
            errors.Add("reason", "Please write the reason for reversing this payment.");
        }
        else if (reason.Length is < 3 or > 500)
        {
            errors.Add("reason", "The reason must be between 3 and 500 characters.");
        }

        errors.ThrowIfAny();

        // student_id of a payment never changes, so it is safe to read it before taking the lock.
        var studentId = await db.Payments.AsNoTracking()
            .Where(p => p.Id == paymentId)
            .Select(p => (long?)p.StudentId)
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException($"Payment #{paymentId} was not found.");

        if (request.BranchId is { } reversedBy && !await db.Branches.AnyAsync(b => b.Id == reversedBy, ct))
        {
            throw new BusinessRuleException("branch_not_found", "The selected branch does not exist. Please pick your branch again.");
        }

        await using var gate = await studentLock.AcquireAsync(studentId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var student = await LockStudentAsync(studentId, ct)
            ?? throw new NotFoundException($"Student #{studentId} was not found.");

        // Read again now that the student is locked: this is the authoritative "already reversed?" check.
        var payment = await db.Payments.AsNoTracking()
            .Include(p => p.Reversal)
            .FirstAsync(p => p.Id == paymentId, ct);

        if (payment.Reversal is { } existing)
        {
            if (idempotencyKey is not null && existing.IdempotencyKey == idempotencyKey)
            {
                return new IdempotentResult<ReversalResultDto>(ToResult(existing, payment, student), Replayed: true);
            }

            throw new ConflictException("payment_already_reversed", $"Receipt {payment.ReceiptNo} has already been reversed. A payment can be reversed only once.");
        }

        var reversal = new PaymentReversal
        {
            PaymentId = payment.Id,
            StudentId = student.Id,
            BranchId = payment.BranchId,
            ReversedByBranchId = request.BranchId,
            Amount = payment.Amount,
            Reason = reason,
            ReversedAt = clock.GetUtcNow(),
            IdempotencyKey = idempotencyKey,
        };
        db.PaymentReversals.Add(reversal);
        student.TotalPaid -= payment.Amount;

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation(DbNames.UxReversalsPayment))
        {
            throw new ConflictException("payment_already_reversed", $"Receipt {payment.ReceiptNo} has already been reversed. A payment can be reversed only once.");
        }
        catch (DbUpdateException ex) when (ex.IsUniqueViolation(DbNames.UxReversalsIdempotencyKey))
        {
            throw IdempotencyKeyReused();
        }

        await tx.CommitAsync(ct);

        logger.LogInformation("Payment {PaymentId} receipt {ReceiptNo} reversed ({Amount} taka) for student {StudentId}; reason: {Reason}; due now {Due}",
            payment.Id, payment.ReceiptNo, payment.Amount, student.Id, reason, student.Due);

        return new IdempotentResult<ReversalResultDto>(ToResult(reversal, payment, student), Replayed: false);
    }

    /// <summary>
    /// Locks the student row until the transaction ends. Every payment and reversal of a student
    /// goes through here, so they run strictly one after another - on any number of instances.
    /// </summary>
    private async Task<Student?> LockStudentAsync(long studentId, CancellationToken ct)
    {
        // Give up after 10 seconds rather than hang for ever; the handler answers 503 "please try again".
        await db.Database.ExecuteSqlRawAsync("SET LOCAL lock_timeout = '10s'", ct);

        var rows = await db.Students
            .FromSql($"SELECT * FROM students WHERE id = {studentId} FOR UPDATE")
            .ToListAsync(ct);

        return rows.FirstOrDefault();
    }

    /// <summary>
    /// Hands out the next receipt serial of a branch.
    ///
    /// The UPDATE locks the branch's counter row until the surrounding transaction ends, so:
    ///  * no duplicates - a second payment for the branch waits here until the first one commits;
    ///  * no gaps - if this payment fails, the increment is rolled back with it.
    /// A database SEQUENCE or a Redis INCR cannot promise the second point: both keep the
    /// increment even when the transaction that asked for it is rolled back.
    /// </summary>
    private async Task<long> NextReceiptSequenceAsync(long branchId, CancellationToken ct)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
        command.CommandText = "UPDATE receipt_counters SET last_seq = last_seq + 1 WHERE branch_id = @branchId RETURNING last_seq";

        var parameter = command.CreateParameter();
        parameter.ParameterName = "branchId";
        parameter.Value = branchId;
        command.Parameters.Add(parameter);

        object? result;
        try
        {
            result = await command.ExecuteScalarAsync(ct);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.CheckViolation)
        {
            // The CHECK on receipt_counters stops the serial at 9,999,999 so a number can never grow to 11 digits.
            throw new ConflictException("receipt_range_exhausted", "This branch has used all of its receipt numbers. Please contact the administrator.");
        }

        return result is long sequence
            ? sequence
            : throw new InvalidOperationException($"Branch {branchId} has no receipt counter row.");
    }

    private static BusinessRuleException IdempotencyKeyReused() => new("idempotency_key_reused",
        "This request key was already used for a different transaction. Please reload the page and try again.");

    private static PaymentReceiptDto ToReceipt(Payment p, Branch branch, Student s) => new(
        p.Id, p.ReceiptNo, s.Id, s.Name, branch.Id, branch.Name, p.Amount, p.ReceivedAt, p.CreatedAt,
        s.TotalPayable, s.TotalPaid, s.Due);

    private static ReversalResultDto ToResult(PaymentReversal r, Payment p, Student s) => new(
        r.Id, p.Id, p.ReceiptNo, s.Id, r.BranchId, r.ReversedByBranchId, r.Amount, r.Reason, r.ReversedAt,
        s.TotalPayable, s.TotalPaid, s.Due);
}
