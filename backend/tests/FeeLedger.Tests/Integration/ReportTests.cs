using System.Net;
using System.Net.Http.Json;
using FeeLedger.Api.Contracts;
using FeeLedger.Api.Domain;

namespace FeeLedger.Tests.Integration;

[Collection(ApiCollection.Name)]
public class ReportTests(ApiFixture fixture)
{
    private readonly TestApi _api = new(fixture.A);

    private static string TodayInDhaka => BangladeshTime.DateOf(DateTimeOffset.UtcNow).ToString("yyyy-MM-dd");

    [Fact]
    public async Task A_payment_is_counted_on_the_bangladesh_day_of_its_receivedAt()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(100000);
        var student = await _api.AdmitAsync(branch, program);

        await _api.PayAsync(student.Id, 100, branch.Id, "2026-11-30T23:59:59+06:00"); // last second of 30 Nov
        await _api.PayAsync(student.Id, 200, branch.Id, "2026-12-01T00:00:00+06:00"); // first second of 1 Dec
        await _api.PayAsync(student.Id, 400, branch.Id, "2026-11-30T18:30:00Z");      // 00:30 on 1 Dec in Dhaka, still 30 Nov in UTC
        await _api.PayAsync(student.Id, 800, branch.Id, "2026-12-01T17:59:59Z");      // 23:59:59 on 1 Dec in Dhaka
        await _api.PayAsync(student.Id, 1600, branch.Id, "2026-12-01T18:00:00Z");     // midnight: already 2 Dec in Dhaka

        var november30 = await _api.GetCollectionsAsync(branch.Id, "2026-11-30");
        var december1 = await _api.GetCollectionsAsync(branch.Id, "2026-12-01");
        var december2 = await _api.GetCollectionsAsync(branch.Id, "2026-12-02");

        Assert.Equal(100, november30.TotalCollected);
        Assert.Equal(1, november30.PaymentCount);

        Assert.Equal(200 + 400 + 800, december1.TotalCollected);
        Assert.Equal(3, december1.PaymentCount);
        Assert.Equal(new DateOnly(2026, 12, 1), december1.Date);

        Assert.Equal(1600, december2.TotalCollected);
    }

    [Fact]
    public async Task A_reversal_is_counted_on_the_day_it_is_done_and_never_changes_the_payment_day()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(100000);
        var student = await _api.AdmitAsync(branch, program);
        var old = await _api.PayAsync(student.Id, 5000, branch.Id, "2026-10-10T11:00:00+06:00");
        await _api.PayAsync(student.Id, 1200, branch.Id);

        var before = await _api.GetCollectionsAsync(branch.Id, "2026-10-10");
        await _api.ReverseAsync(old.Id, "Cheque bounced");
        var after = await _api.GetCollectionsAsync(branch.Id, "2026-10-10");

        // 10 October reads exactly as it did before the reversal.
        Assert.Equal(5000, after.TotalCollected);
        Assert.Equal(0, after.TotalReversed);
        Assert.Equal(5000, after.NetCollection);
        Assert.Equal(before.Payments.Select(p => p.ReceiptNo), after.Payments.Select(p => p.ReceiptNo));
        Assert.Empty(after.Reversals);

        // The reversal belongs to today.
        var today = await _api.GetCollectionsAsync(branch.Id, TodayInDhaka);
        Assert.Equal(1200, today.TotalCollected);
        Assert.Equal(5000, today.TotalReversed);
        Assert.Equal(-3800, today.NetCollection);
        var line = Assert.Single(today.Reversals);
        Assert.Equal(old.ReceiptNo, line.ReceiptNo);
        Assert.Equal("Cheque bounced", line.Reason);
    }

    [Fact]
    public async Task A_reversal_is_reported_at_the_branch_of_the_original_payment()
    {
        var takenAt = await _api.CreateBranchAsync();
        var reversedFrom = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(100000);
        var student = await _api.AdmitAsync(takenAt, program);
        var payment = await _api.PayAsync(student.Id, 3000, takenAt.Id);

        // The person reversing is sitting at another branch.
        await _api.ReverseAsync(payment.Id, "Entered for the wrong student", reversedFrom.Id);

        var original = await _api.GetCollectionsAsync(takenAt.Id, TodayInDhaka);
        Assert.Equal(3000, original.TotalCollected);
        Assert.Equal(3000, original.TotalReversed);
        Assert.Equal(0, original.NetCollection);

        var other = await _api.GetCollectionsAsync(reversedFrom.Id, TodayInDhaka);
        Assert.Equal(0, other.TotalReversed);
        Assert.Empty(other.Reversals);
    }

    [Fact]
    public async Task Collections_only_include_the_requested_branch_and_default_to_today()
    {
        var north = await _api.CreateBranchAsync();
        var south = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(100000);
        var student = await _api.AdmitAsync(north, program);
        await _api.PayAsync(student.Id, 1000, north.Id);
        await _api.PayAsync(student.Id, 2500, south.Id);

        var northToday = await _api.GetCollectionsAsync(north.Id);
        var southToday = await _api.GetCollectionsAsync(south.Id);

        Assert.Equal(TodayInDhaka, northToday.Date.ToString("yyyy-MM-dd"));
        Assert.Equal(1000, northToday.TotalCollected);
        Assert.Equal(2500, southToday.TotalCollected);
        Assert.Equal(north.Code, northToday.BranchCode);

        var payment = Assert.Single(southToday.Payments);
        Assert.Equal(student.Id, payment.StudentId);
        Assert.StartsWith(south.Code, payment.ReceiptNo);
    }

    [Theory]
    [InlineData("08-12-2026")]
    [InlineData("2026/12/08")]
    [InlineData("2026-02-30")]
    [InlineData("today")]
    public async Task A_malformed_date_is_a_400(string date)
    {
        var branch = await _api.CreateBranchAsync();

        var response = await _api.Client.GetAsync($"/branches/{branch.Id}/collections?date={date}");

        var problem = await response.ReadProblemAsync(HttpStatusCode.BadRequest);
        Assert.True(problem.Errors!.ContainsKey("date"));
    }

    [Fact]
    public async Task Reports_for_an_unknown_branch_are_404()
    {
        await (await _api.Client.GetAsync("/branches/999999999/collections?date=2026-12-08")).ReadProblemAsync(HttpStatusCode.NotFound);
        await (await _api.Client.GetAsync("/branches/999999999/due-report")).ReadProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Due_report_groups_the_students_of_a_branch_by_program()
    {
        var branch = await _api.CreateBranchAsync();
        var otherBranch = await _api.CreateBranchAsync();
        var web = await _api.CreateProgramAsync(10000);
        var data = await _api.CreateProgramAsync(20000);

        var webA = await _api.AdmitAsync(branch, web);
        var webB = await _api.AdmitAsync(branch, web, discountPercent: 50);
        var dataA = await _api.AdmitAsync(branch, data);
        await _api.AdmitAsync(otherBranch, data); // admitted elsewhere: must not appear

        await _api.PayAsync(webA.Id, 4000, branch.Id);
        await _api.PayAsync(webB.Id, 5000, otherBranch.Id); // paid in full at another counter: still this branch's student
        var mistaken = await _api.PayAsync(dataA.Id, 20000, branch.Id);
        await _api.ReverseAsync(mistaken.Id);

        var report = await _api.Client.GetFromJsonAsync<DueReportDto>($"/branches/{branch.Id}/due-report", TestApi.Json);

        Assert.Equal(3, report!.StudentCount);
        Assert.Equal(2, report.StudentsWithDue);
        Assert.Equal(35000, report.TotalPayable);
        Assert.Equal(9000, report.TotalPaid);
        Assert.Equal(26000, report.TotalDue);

        var webRow = report.Programs.Single(p => p.ProgramId == web.Id);
        Assert.Equal(2, webRow.StudentCount);
        Assert.Equal(1, webRow.StudentsWithDue);
        Assert.Equal(6000, webRow.TotalDue);

        var dataRow = report.Programs.Single(p => p.ProgramId == data.Id);
        Assert.Equal(1, dataRow.StudentCount);
        Assert.Equal(20000, dataRow.TotalDue);

        Assert.Equal(report.TotalDue, report.Programs.Sum(p => p.TotalDue));
    }
}
