using System.Net;
using System.Net.Http.Json;
using FeeLedger.Api.Contracts;

namespace FeeLedger.Tests.Integration;

[Collection(ApiCollection.Name)]
public class CatalogTests(ApiFixture fixture)
{
    private readonly TestApi _api = new(fixture.A);

    [Fact]
    public async Task Creating_a_branch_assigns_a_unique_three_digit_code()
    {
        var first = await _api.CreateBranchAsync();
        var second = await _api.CreateBranchAsync();

        Assert.Matches("^[1-9][0-9]{2}$", first.Code);
        Assert.Matches("^[1-9][0-9]{2}$", second.Code);
        Assert.NotEqual(first.Code, second.Code);

        var all = await _api.Client.GetFromJsonAsync<List<BranchDto>>("/branches", TestApi.Json);
        Assert.Contains(all!, b => b.Id == first.Id && b.Name == first.Name);
        Assert.Contains(all!, b => b.Id == second.Id);
    }

    [Fact]
    public async Task Branch_name_must_be_present_and_unique_ignoring_case_and_spacing()
    {
        var name = TestApi.Unique("Dhanmondi");
        await _api.CreateBranchAsync(name);

        var duplicate = await _api.Client.PostAsJsonAsync("/branches", new { name = "  " + name.ToUpperInvariant() + " " });
        var conflict = await duplicate.ReadProblemAsync(HttpStatusCode.Conflict);
        Assert.Equal("branch_name_taken", conflict.Code);

        var empty = await _api.Client.PostAsJsonAsync("/branches", new { name = "   " });
        var invalid = await empty.ReadProblemAsync(HttpStatusCode.BadRequest);
        Assert.True(invalid.Errors!.ContainsKey("name"));
    }

    [Fact]
    public async Task A_program_is_created_with_its_courses_and_listed_with_current_fees()
    {
        var program = await _api.CreateProgramAsync(12000, 15000, 8000);

        Assert.Equal(3, program.Courses.Count);
        Assert.Equal([12000L, 15000L, 8000L], program.Courses.Select(c => c.Fee));

        var all = await _api.Client.GetFromJsonAsync<List<ProgramDto>>("/programs", TestApi.Json);
        var listed = Assert.Single(all!, p => p.Id == program.Id);
        Assert.Equal(3, listed.Courses.Count);
    }

    [Theory]
    [InlineData("""{"name":"","courses":[{"name":"A","fee":100}]}""", "name")]
    [InlineData("""{"name":"No courses","courses":[]}""", "courses")]
    [InlineData("""{"name":"Zero fee","courses":[{"name":"A","fee":0}]}""", "courses[0].fee")]
    [InlineData("""{"name":"Negative fee","courses":[{"name":"A","fee":-5}]}""", "courses[0].fee")]
    [InlineData("""{"name":"Missing fee","courses":[{"name":"A"}]}""", "courses[0].fee")]
    [InlineData("""{"name":"Twice","courses":[{"name":"A","fee":1},{"name":"a","fee":2}]}""", "courses[1].name")]
    [InlineData("""{"name":"Fraction","courses":[{"name":"A","fee":100.5}]}""", "courses[0].fee")]
    [InlineData("""{"name":"Text fee","courses":[{"name":"A","fee":"lots"}]}""", "courses[0].fee")]
    public async Task Invalid_programs_are_rejected_with_the_offending_field(string json, string expectedField)
    {
        var response = await _api.Client.PostAsync("/programs", new StringContent(json, System.Text.Encoding.UTF8, "application/json"));

        var problem = await response.ReadProblemAsync(HttpStatusCode.BadRequest);
        Assert.True(problem.Errors!.ContainsKey(expectedField), $"Expected an error for '{expectedField}' but got: {string.Join(", ", problem.Errors.Keys)}");
    }

    [Fact]
    public async Task Changing_a_course_fee_is_visible_at_once_even_though_programs_are_cached()
    {
        var program = await _api.CreateProgramAsync(10000);
        var course = program.Courses[0];

        // Warm the Redis cache on BOTH instances' view of the catalogue.
        await fixture.A.GetAsync("/programs");
        await fixture.B.GetAsync("/programs");

        var patch = await fixture.A.PatchAsJsonAsync($"/courses/{course.Id}", new { fee = 12500 });
        var updated = await patch.ReadAsync<CourseDto>(HttpStatusCode.OK);
        Assert.Equal(12500, updated.Fee);

        // The other instance must not serve the old fee from cache.
        var seenByB = await fixture.B.GetFromJsonAsync<List<ProgramDto>>("/programs", TestApi.Json);
        Assert.Equal(12500, seenByB!.Single(p => p.Id == program.Id).Courses[0].Fee);
    }

    [Fact]
    public async Task Course_fee_change_validates_input_and_existence()
    {
        var program = await _api.CreateProgramAsync(10000);
        var courseId = program.Courses[0].Id;

        var zero = await _api.Client.PatchAsJsonAsync($"/courses/{courseId}", new { fee = 0 });
        await zero.ReadProblemAsync(HttpStatusCode.BadRequest);

        var missing = await _api.Client.PatchAsJsonAsync($"/courses/{courseId}", new { });
        await missing.ReadProblemAsync(HttpStatusCode.BadRequest);

        var unknown = await _api.Client.PatchAsJsonAsync("/courses/999999999", new { fee = 100 });
        await unknown.ReadProblemAsync(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Health_endpoints_report_ready()
    {
        Assert.Equal(HttpStatusCode.OK, (await _api.Client.GetAsync("/health")).StatusCode);

        var ready = await _api.Client.GetAsync("/health/ready");
        var body = await ready.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Contains("\"postgres\":\"up\"", body);
        Assert.Contains("\"redis\":\"up\"", body);
    }
}
