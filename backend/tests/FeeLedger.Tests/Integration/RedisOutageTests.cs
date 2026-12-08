using System.Net;
using FeeLedger.Api.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace FeeLedger.Tests.Integration;

/// <summary>
/// Redis is a helper, not a dependency: with Redis unreachable every screen must keep working and
/// every money rule must still hold, because the guarantees live in PostgreSQL.
/// </summary>
[Collection(ApiCollection.Name)]
public class RedisOutageTests
{
    // The fixture is requested only so that its PostgreSQL container is up; this test builds its own host.
    public RedisOutageTests(ApiFixture fixture) => ArgumentNullException.ThrowIfNull(fixture);

    [Fact]
    public async Task With_redis_down_the_application_still_works_and_still_enforces_the_money_rules()
    {
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.ConfigureTestServices(services =>
                services.AddSingleton<IConnectionMultiplexer>(_ =>
                {
                    // Nothing listens on port 1: this multiplexer never connects.
                    var options = ConfigurationOptions.Parse("127.0.0.1:1");
                    options.AbortOnConnectFail = false;
                    options.ConnectTimeout = 200;
                    options.BacklogPolicy = BacklogPolicy.FailFast;
                    return ConnectionMultiplexer.Connect(options);
                })));

        using var client = factory.CreateClient();
        var api = new TestApi(client);

        var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Contains("\"redis\":\"down\"", await ready.Content.ReadAsStringAsync());

        var branch = await api.CreateBranchAsync();
        var program = await api.CreateProgramAsync(1000);
        var student = await api.AdmitAsync(branch, program);

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => api.PayRawAsync(student.Id, 100, branch.Id)));

        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));

        var account = await api.GetStudentAsync(student.Id);
        Assert.Equal(0, account.Due);
        Assert.Equal(Enumerable.Range(1, 10), account.Payments.Select(p => int.Parse(p.ReceiptNo[3..])).Order());

        var reversal = await api.ReverseAsync(account.Payments[0].Id);
        Assert.Equal(100, reversal.Due);
    }
}
