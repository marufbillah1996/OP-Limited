using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FeeLedger.Api.Contracts;

namespace FeeLedger.Tests.Integration;

/// <summary>The error body every failing endpoint returns (RFC 7807 plus our own fields).</summary>
public sealed record Problem(string? Title, int? Status, string? Detail, string? Code, Dictionary<string, string[]>? Errors);

/// <summary>Small helpers that keep the tests readable: each one is a single HTTP call.</summary>
public sealed class TestApi(HttpClient client)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static long _mobileCounter = Random.Shared.NextInt64(100_000_000, 800_000_000);

    public HttpClient Client { get; } = client;

    public static string NewMobile() => $"01{Interlocked.Increment(ref _mobileCounter):D9}";

    public static string Unique(string prefix) => $"{prefix} {Guid.NewGuid():N}"[..(prefix.Length + 13)];

    public async Task<BranchDto> CreateBranchAsync(string? name = null)
    {
        var response = await Client.PostAsJsonAsync("/branches", new { name = name ?? Unique("Branch") });
        return await response.ReadAsync<BranchDto>(HttpStatusCode.Created);
    }

    public async Task<ProgramDto> CreateProgramAsync(params long[] fees)
    {
        var courses = fees.Select((fee, i) => new { name = $"Course {i + 1}", fee }).ToArray();
        var response = await Client.PostAsJsonAsync("/programs", new { name = Unique("Program"), courses });
        return await response.ReadAsync<ProgramDto>(HttpStatusCode.Created);
    }

    public Task<HttpResponseMessage> AdmitRawAsync(object body, Guid? idempotencyKey = null) =>
        SendAsync(HttpMethod.Post, "/students", body, idempotencyKey);

    public async Task<StudentDetailDto> AdmitAsync(BranchDto branch, ProgramDto program, decimal discountPercent = 0, string? mobile = null, string? name = null)
    {
        var response = await AdmitRawAsync(new
        {
            name = name ?? "Test Student",
            mobile = mobile ?? NewMobile(),
            branchId = branch.Id,
            programId = program.Id,
            courseIds = program.Courses.Select(c => c.Id),
            discountPercent,
        });
        return await response.ReadAsync<StudentDetailDto>(HttpStatusCode.Created);
    }

    public Task<HttpResponseMessage> PayRawAsync(long studentId, object body, Guid? idempotencyKey = null, HttpClient? via = null) =>
        SendAsync(HttpMethod.Post, $"/students/{studentId}/payments", body, idempotencyKey, via);

    public Task<HttpResponseMessage> PayRawAsync(long studentId, long amount, long branchId, string? receivedAt = null, Guid? idempotencyKey = null, HttpClient? via = null) =>
        PayRawAsync(studentId, new { amount, branchId, receivedAt }, idempotencyKey, via);

    public async Task<PaymentReceiptDto> PayAsync(long studentId, long amount, long branchId, string? receivedAt = null)
    {
        var response = await PayRawAsync(studentId, amount, branchId, receivedAt);
        return await response.ReadAsync<PaymentReceiptDto>(HttpStatusCode.Created);
    }

    public Task<HttpResponseMessage> ReverseRawAsync(long paymentId, string? reason = "Wrong amount typed", long? branchId = null, Guid? idempotencyKey = null, HttpClient? via = null) =>
        SendAsync(HttpMethod.Post, $"/payments/{paymentId}/reversal", new { reason, branchId }, idempotencyKey, via);

    public async Task<ReversalResultDto> ReverseAsync(long paymentId, string reason = "Wrong amount typed", long? branchId = null)
    {
        var response = await ReverseRawAsync(paymentId, reason, branchId);
        return await response.ReadAsync<ReversalResultDto>(HttpStatusCode.Created);
    }

    public async Task<StudentDetailDto> GetStudentAsync(long studentId)
    {
        var response = await Client.GetAsync($"/students/{studentId}");
        return await response.ReadAsync<StudentDetailDto>(HttpStatusCode.OK);
    }

    public async Task<CollectionReportDto> GetCollectionsAsync(long branchId, string? date = null)
    {
        var response = await Client.GetAsync($"/branches/{branchId}/collections{(date is null ? string.Empty : $"?date={date}")}");
        return await response.ReadAsync<CollectionReportDto>(HttpStatusCode.OK);
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, object body, Guid? idempotencyKey, HttpClient? via = null)
    {
        var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body, options: Json) };
        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey.Value.ToString());
        }

        return (via ?? Client).SendAsync(request);
    }
}

public static class HttpResponseExtensions
{
    /// <summary>Asserts the status code (showing the body when it is wrong) and reads the JSON body.</summary>
    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response, HttpStatusCode expected)
    {
        var body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {(int)expected} but got {(int)response.StatusCode}: {body}");
        return JsonSerializer.Deserialize<T>(body, TestApi.Json)!;
    }

    public static async Task<Problem> ReadProblemAsync(this HttpResponseMessage response, HttpStatusCode expected)
    {
        var problem = await response.ReadAsync<Problem>(expected);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal((int)expected, problem.Status);
        Assert.False(string.IsNullOrWhiteSpace(problem.Detail), "Every error must carry a human-readable detail.");
        Assert.False(string.IsNullOrWhiteSpace(problem.Code), "Every error must carry a machine-readable code.");
        return problem;
    }
}
