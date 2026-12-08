using System.Net;
using FeeLedger.Api.Contracts;

namespace FeeLedger.Tests.Integration;

[Collection(ApiCollection.Name)]
public class ReversalTests(ApiFixture fixture)
{
    private readonly TestApi _api = new(fixture.A);

    [Fact]
    public async Task Reversing_a_payment_restores_the_due_and_keeps_the_payment_on_record()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);
        var wrong = await _api.PayAsync(student.Id, 7000, branch.Id);
        var right = await _api.PayAsync(student.Id, 700, branch.Id);

        var reversal = await _api.ReverseAsync(wrong.Id, "Typed 7000 instead of 700", branch.Id);

        Assert.Equal(wrong.Id, reversal.PaymentId);
        Assert.Equal(wrong.ReceiptNo, reversal.ReceiptNo);
        Assert.Equal(7000, reversal.Amount);
        Assert.Equal(700, reversal.TotalPaid);
        Assert.Equal(9300, reversal.Due);

        var account = await _api.GetStudentAsync(student.Id);
        Assert.Equal(700, account.TotalPaid);
        Assert.Equal(9300, account.Due);
        Assert.Equal(2, account.Payments.Count); // nothing was deleted

        var reversed = account.Payments.Single(p => p.Id == wrong.Id);
        Assert.True(reversed.IsReversed);
        Assert.Equal("Typed 7000 instead of 700", reversed.Reversal!.Reason);
        Assert.Equal(branch.Id, reversed.Reversal.ReversedByBranchId);
        Assert.Equal(7000, reversed.Amount); // the original row is untouched

        Assert.False(account.Payments.Single(p => p.Id == right.Id).IsReversed);
    }

    [Fact]
    public async Task A_payment_can_be_reversed_only_once()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);
        var payment = await _api.PayAsync(student.Id, 5000, branch.Id);

        await _api.ReverseAsync(payment.Id);
        var second = await _api.ReverseRawAsync(payment.Id, "Trying again");

        var problem = await second.ReadProblemAsync(HttpStatusCode.Conflict);
        Assert.Equal("payment_already_reversed", problem.Code);
        Assert.Contains(payment.ReceiptNo, problem.Detail);
        Assert.Equal(0, (await _api.GetStudentAsync(student.Id)).TotalPaid);
    }

    [Fact]
    public async Task The_receipt_number_of_a_reversed_payment_is_never_given_out_again()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);

        var first = await _api.PayAsync(student.Id, 10000, branch.Id);
        await _api.ReverseAsync(first.Id);
        var second = await _api.PayAsync(student.Id, 10000, branch.Id);

        Assert.Equal($"{branch.Code}0000001", first.ReceiptNo);
        Assert.Equal($"{branch.Code}0000002", second.ReceiptNo);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ab")]
    public async Task A_reason_is_required(string? reason)
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);
        var payment = await _api.PayAsync(student.Id, 5000, branch.Id);

        var response = await _api.ReverseRawAsync(payment.Id, reason);

        var problem = await response.ReadProblemAsync(HttpStatusCode.BadRequest);
        Assert.True(problem.Errors!.ContainsKey("reason"));
        Assert.Equal(5000, (await _api.GetStudentAsync(student.Id)).TotalPaid);
    }

    [Fact]
    public async Task Unknown_payment_is_404()
    {
        await (await _api.ReverseRawAsync(999999999)).ReadProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Repeating_a_reversal_with_the_same_idempotency_key_returns_the_same_reversal()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);
        var payment = await _api.PayAsync(student.Id, 5000, branch.Id);
        var key = Guid.NewGuid();

        var first = await (await _api.ReverseRawAsync(payment.Id, idempotencyKey: key)).ReadAsync<ReversalResultDto>(HttpStatusCode.Created);
        var replay = await (await _api.ReverseRawAsync(payment.Id, idempotencyKey: key)).ReadAsync<ReversalResultDto>(HttpStatusCode.OK);

        Assert.Equal(first.Id, replay.Id);

        // A different key is a genuinely new attempt, so it gets the 409.
        await (await _api.ReverseRawAsync(payment.Id, idempotencyKey: Guid.NewGuid())).ReadProblemAsync(HttpStatusCode.Conflict);
    }
}
