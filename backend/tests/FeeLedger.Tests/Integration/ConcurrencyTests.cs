using System.Net;
using FeeLedger.Api.Contracts;

namespace FeeLedger.Tests.Integration;

/// <summary>
/// The rules that only break under load. Every test fires its requests at the same moment and
/// alternates them between TWO application instances that share one database and one Redis.
/// </summary>
[Collection(ApiCollection.Name)]
public class ConcurrencyTests(ApiFixture fixture)
{
    private readonly TestApi _api = new(fixture.A);

    private HttpClient Instance(int i) => i % 2 == 0 ? fixture.A : fixture.B;

    [Fact]
    public async Task Many_cashiers_paying_one_student_at_once_can_never_collect_more_than_the_due()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(1000);
        var student = await _api.AdmitAsync(branch, program);

        // 40 payments of 100 against a due of 1000: exactly 10 may succeed.
        var responses = await Task.WhenAll(Enumerable.Range(0, 40)
            .Select(i => _api.PayRawAsync(student.Id, 100, branch.Id, via: Instance(i))));

        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(30, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));

        var account = await _api.GetStudentAsync(student.Id);
        Assert.Equal(1000, account.TotalPaid);
        Assert.Equal(0, account.Due);
        Assert.Equal(10, account.Payments.Count);

        // The 30 refusals did not consume receipt numbers: 1..10 with no hole and no repeat.
        AssertGapless(branch, account.Payments.Select(p => p.ReceiptNo), expectedCount: 10);
    }

    [Fact]
    public async Task Receipt_numbers_of_a_branch_stay_gapless_and_unique_when_payments_race_and_some_fail()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(500);
        var students = new List<StudentDetailDto>();
        for (var i = 0; i < 15; i++)
        {
            students.Add(await _api.AdmitAsync(branch, program));
        }

        // Each student is asked for 300 three times (900 against a due of 500), so for every
        // student one payment succeeds and two are refused - failures are mixed in everywhere.
        var responses = await Task.WhenAll(Enumerable.Range(0, 45)
            .Select(i => _api.PayRawAsync(students[i % students.Count].Id, 300, branch.Id, via: Instance(i))));

        var succeeded = responses.Where(r => r.StatusCode == HttpStatusCode.Created).ToList();
        Assert.Equal(15, succeeded.Count);
        Assert.Equal(30, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));

        var receipts = new List<string>();
        foreach (var response in succeeded)
        {
            receipts.Add((await response.ReadAsync<PaymentReceiptDto>(HttpStatusCode.Created)).ReceiptNo);
        }

        AssertGapless(branch, receipts, expectedCount: 15);
    }

    [Fact]
    public async Task Branches_number_their_receipts_independently_under_load()
    {
        var north = await _api.CreateBranchAsync();
        var south = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(100000);
        var student = await _api.AdmitAsync(north, program);

        var responses = await Task.WhenAll(Enumerable.Range(0, 30)
            .Select(i => _api.PayRawAsync(student.Id, 10, (i % 3 == 0 ? south : north).Id, via: Instance(i))));

        var receipts = new List<PaymentReceiptDto>();
        foreach (var response in responses)
        {
            receipts.Add(await response.ReadAsync<PaymentReceiptDto>(HttpStatusCode.Created));
        }

        AssertGapless(north, receipts.Where(r => r.BranchId == north.Id).Select(r => r.ReceiptNo), expectedCount: 20);
        AssertGapless(south, receipts.Where(r => r.BranchId == south.Id).Select(r => r.ReceiptNo), expectedCount: 10);
    }

    [Fact]
    public async Task A_payment_reversed_by_many_people_at_once_is_reversed_exactly_once()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);
        var payment = await _api.PayAsync(student.Id, 4000, branch.Id);

        var responses = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(i => _api.ReverseRawAsync(payment.Id, $"Attempt {i}", via: Instance(i))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(19, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        var account = await _api.GetStudentAsync(student.Id);
        Assert.Equal(0, account.TotalPaid);
        Assert.Equal(10000, account.Due);
    }

    [Fact]
    public async Task A_double_click_sends_the_same_idempotency_key_and_creates_a_single_payment()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);
        var key = Guid.NewGuid();

        var responses = await Task.WhenAll(Enumerable.Range(0, 10)
            .Select(i => _api.PayRawAsync(student.Id, 500, branch.Id, idempotencyKey: key, via: Instance(i))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.OK));

        var receipts = new HashSet<string>();
        foreach (var response in responses)
        {
            receipts.Add((await response.ReadAsync<PaymentReceiptDto>(response.StatusCode)).ReceiptNo);
        }

        Assert.Single(receipts);

        var account = await _api.GetStudentAsync(student.Id);
        Assert.Single(account.Payments);
        Assert.Equal(500, account.TotalPaid);
    }

    [Fact]
    public async Task An_idempotency_key_cannot_be_reused_for_a_different_payment()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var student = await _api.AdmitAsync(branch, program);
        var key = Guid.NewGuid();

        await (await _api.PayRawAsync(student.Id, 500, branch.Id, idempotencyKey: key)).ReadAsync<PaymentReceiptDto>(HttpStatusCode.Created);
        var different = await _api.PayRawAsync(student.Id, 900, branch.Id, idempotencyKey: key);

        Assert.Equal("idempotency_key_reused", (await different.ReadProblemAsync(HttpStatusCode.UnprocessableEntity)).Code);
        Assert.Equal(500, (await _api.GetStudentAsync(student.Id)).TotalPaid);
    }

    [Fact]
    public async Task Payments_and_reversals_racing_on_one_student_keep_the_books_consistent()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(5000);
        var student = await _api.AdmitAsync(branch, program);

        var seeded = new List<PaymentReceiptDto>();
        for (var i = 0; i < 5; i++)
        {
            seeded.Add(await _api.PayAsync(student.Id, 500, branch.Id));
        }

        // 5 reversals (each attempted twice) racing with 20 new payments of 400.
        var reversals = seeded.SelectMany(p => new[] { p, p })
            .Select((p, i) => _api.ReverseRawAsync(p.Id, "Racing reversal", via: Instance(i)));
        var payments = Enumerable.Range(0, 20)
            .Select(i => _api.PayRawAsync(student.Id, 400, branch.Id, via: Instance(i + 1)));

        var responses = await Task.WhenAll(reversals.Concat(payments));
        Assert.DoesNotContain(responses, r => (int)r.StatusCode >= 500);

        var account = await _api.GetStudentAsync(student.Id);
        var notReversed = account.Payments.Where(p => !p.IsReversed).Sum(p => p.Amount);

        Assert.Equal(notReversed, account.TotalPaid);                          // the stored total matches the ledger
        Assert.Equal(account.TotalPayable - notReversed, account.Due);         // due = payable - payments not reversed
        Assert.InRange(account.TotalPaid, 0, account.TotalPayable);            // never over-collected
        Assert.Equal(5, account.Payments.Count(p => p.IsReversed));            // each seeded payment reversed exactly once
        AssertGapless(branch, account.Payments.Select(p => p.ReceiptNo), account.Payments.Count);
    }

    private static void AssertGapless(BranchDto branch, IEnumerable<string> receiptNumbers, int expectedCount)
    {
        var numbers = receiptNumbers.ToList();
        Assert.Equal(expectedCount, numbers.Count);
        Assert.All(numbers, n =>
        {
            Assert.Equal(10, n.Length);
            Assert.StartsWith(branch.Code, n);
        });

        var serials = numbers.Select(n => int.Parse(n[3..])).Order().ToList();
        Assert.Equal(Enumerable.Range(1, expectedCount), serials);
    }
}
