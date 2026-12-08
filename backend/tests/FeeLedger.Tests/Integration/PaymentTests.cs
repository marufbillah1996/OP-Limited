using System.Net;
using FeeLedger.Api.Contracts;
using Npgsql;

namespace FeeLedger.Tests.Integration;

[Collection(ApiCollection.Name)]
public class PaymentTests(ApiFixture fixture)
{
    private readonly TestApi _api = new(fixture.A);

    [Fact]
    public async Task A_payment_gets_a_ten_digit_receipt_number_and_reduces_the_due()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);

        var first = await _api.PayAsync(student.Id, 3000, branch.Id);
        var second = await _api.PayAsync(student.Id, 2000, branch.Id);

        Assert.Equal($"{branch.Code}0000001", first.ReceiptNo);
        Assert.Equal($"{branch.Code}0000002", second.ReceiptNo);
        Assert.Matches("^[0-9]{10}$", first.ReceiptNo);
        Assert.Equal(7000, first.Due);
        Assert.Equal(5000, second.Due);
        Assert.Equal(5000, second.TotalPaid);

        var account = await _api.GetStudentAsync(student.Id);
        Assert.Equal(5000, account.TotalPaid);
        Assert.Equal(5000, account.Due);
        Assert.Equal(2, account.Payments.Count);
        Assert.All(account.Payments, p => Assert.False(p.IsReversed));
    }

    [Fact]
    public async Task More_than_the_due_is_refused_with_422_and_nothing_is_saved()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);
        await _api.PayAsync(student.Id, 6000, branch.Id);

        var tooMuch = await _api.PayRawAsync(student.Id, 4001, branch.Id);
        var problem = await tooMuch.ReadProblemAsync(HttpStatusCode.UnprocessableEntity);
        Assert.Equal("amount_exceeds_due", problem.Code);
        Assert.Contains("4,000", problem.Detail);

        // Exactly the due is fine, and then nothing more can be taken.
        var exact = await _api.PayAsync(student.Id, 4000, branch.Id);
        Assert.Equal(0, exact.Due);
        Assert.Equal($"{branch.Code}0000002", exact.ReceiptNo); // the refused payment did not burn a number

        var afterFull = await _api.PayRawAsync(student.Id, 1, branch.Id);
        await afterFull.ReadProblemAsync(HttpStatusCode.UnprocessableEntity);
    }

    [Theory]
    [InlineData("""{"amount":0,"branchId":BRANCH}""", "amount")]
    [InlineData("""{"amount":-100,"branchId":BRANCH}""", "amount")]
    [InlineData("""{"amount":100.5,"branchId":BRANCH}""", "amount")]
    [InlineData("""{"amount":"abc","branchId":BRANCH}""", "amount")]
    [InlineData("""{"branchId":BRANCH}""", "amount")]
    [InlineData("""{"amount":100}""", "branchId")]
    [InlineData("""{"amount":100,"branchId":BRANCH,"receivedAt":"not a date"}""", "receivedAt")]
    public async Task Invalid_payment_input_is_a_400_naming_the_field(string template, string expectedField)
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);
        var json = template.Replace("BRANCH", branch.Id.ToString());

        var response = await _api.Client.PostAsync($"/students/{student.Id}/payments",
            new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        var problem = await response.ReadProblemAsync(HttpStatusCode.BadRequest);
        Assert.True(problem.Errors!.ContainsKey(expectedField), $"Expected an error for '{expectedField}' but got: {string.Join(", ", problem.Errors.Keys)}");
        Assert.Equal(0, (await _api.GetStudentAsync(student.Id)).TotalPaid);
    }

    [Fact]
    public async Task Unknown_student_is_404_and_unknown_branch_is_422()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);

        await (await _api.PayRawAsync(999999999, 100, branch.Id)).ReadProblemAsync(HttpStatusCode.NotFound);

        var unknownBranch = await _api.PayRawAsync(student.Id, 100, 999999999);
        Assert.Equal("branch_not_found", (await unknownBranch.ReadProblemAsync(HttpStatusCode.UnprocessableEntity)).Code);
    }

    [Fact]
    public async Task ReceivedAt_cannot_be_in_the_future_but_may_be_in_the_past()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);

        var future = await _api.PayRawAsync(student.Id, 100, branch.Id, DateTimeOffset.UtcNow.AddMinutes(5).ToString("O"));
        Assert.Equal("received_at_in_future", (await future.ReadProblemAsync(HttpStatusCode.UnprocessableEntity)).Code);

        // A future time written in another offset is still the future.
        var futureInDhaka = DateTimeOffset.UtcNow.AddHours(2).ToOffset(TimeSpan.FromHours(6)).ToString("yyyy-MM-dd'T'HH:mm:sszzz");
        await (await _api.PayRawAsync(student.Id, 100, branch.Id, futureInDhaka)).ReadProblemAsync(HttpStatusCode.UnprocessableEntity);

        var past = await _api.PayAsync(student.Id, 100, branch.Id, "2026-01-15T10:30:00+06:00");
        Assert.Equal(DateTimeOffset.Parse("2026-01-15T04:30:00Z"), past.ReceivedAt);

        // Without receivedAt the server clock is used.
        var now = await _api.PayAsync(student.Id, 100, branch.Id);
        Assert.InRange(now.ReceivedAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddSeconds(1));
    }

    [Fact]
    public async Task ReceivedAt_without_an_offset_is_read_as_bangladesh_time_and_returned_in_bangladesh_time()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);

        var response = await _api.PayRawAsync(student.Id, 100, branch.Id, "2026-03-01T09:15:00");
        var raw = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Contains("\"receivedAt\":\"2026-03-01T09:15:00.000+06:00\"", raw);
    }

    [Fact]
    public async Task Any_branch_can_take_a_payment_and_the_receipt_carries_that_branch()
    {
        var admissionBranch = await _api.CreateBranchAsync();
        var otherBranch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(admissionBranch, program);

        var atHome = await _api.PayAsync(student.Id, 1000, admissionBranch.Id);
        var elsewhere = await _api.PayAsync(student.Id, 1000, otherBranch.Id);

        Assert.StartsWith(admissionBranch.Code, atHome.ReceiptNo);
        Assert.StartsWith(otherBranch.Code, elsewhere.ReceiptNo);
        Assert.Equal(otherBranch.Id, elsewhere.BranchId);
        Assert.EndsWith("0000001", elsewhere.ReceiptNo); // each branch has its own serial
    }

    [Fact]
    public async Task The_database_itself_refuses_to_change_or_delete_ledger_rows()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);
        var payment = await _api.PayAsync(student.Id, 1000, branch.Id);
        await _api.ReverseAsync(payment.Id);

        await using var connection = new NpgsqlConnection(fixture.PostgresConnectionString);
        await connection.OpenAsync();

        string[] forbidden =
        [
            $"UPDATE payments SET amount = 1 WHERE id = {payment.Id}",
            $"DELETE FROM payments WHERE id = {payment.Id}",
            $"UPDATE payment_reversals SET reason = 'tampered' WHERE payment_id = {payment.Id}",
            $"DELETE FROM payment_reversals WHERE payment_id = {payment.Id}",
            $"UPDATE student_courses SET fee = 1, payable = 1, discount = 0 WHERE student_id = {student.Id}",
            $"UPDATE students SET total_fee = 1, total_payable = 1 WHERE id = {student.Id}",
        ];

        foreach (var sql in forbidden)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
            Assert.Equal(PostgresErrorCodes.RestrictViolation, error.SqlState);
        }

        // And the CHECK constraint is the last line of defence against an over-payment.
        await using var overpay = new NpgsqlCommand($"UPDATE students SET total_paid = total_payable + 1 WHERE id = {student.Id}", connection);
        var check = await Assert.ThrowsAsync<PostgresException>(() => overpay.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.CheckViolation, check.SqlState);
    }
}
