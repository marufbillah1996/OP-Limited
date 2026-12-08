using System.Net;
using System.Net.Http.Json;
using FeeLedger.Api.Contracts;

namespace FeeLedger.Tests.Integration;

[Collection(ApiCollection.Name)]
public class AdmissionTests(ApiFixture fixture)
{
    private readonly TestApi _api = new(fixture.A);

    [Fact]
    public async Task Admission_returns_course_wise_fee_discount_and_payable()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(500, 250, 125);

        var student = await _api.AdmitAsync(branch, program, discountPercent: 10);

        // 875 x 10% = 87.5 -> 88 (exactly .5 goes up)
        Assert.Equal(875, student.TotalFee);
        Assert.Equal(88, student.TotalDiscount);
        Assert.Equal(787, student.TotalPayable);
        Assert.Equal(0, student.TotalPaid);
        Assert.Equal(787, student.Due);
        Assert.Equal(10m, student.DiscountPercent);

        Assert.Equal([500L, 250L, 125L], student.Courses.Select(c => c.Fee));
        Assert.Equal([50L, 25L, 13L], student.Courses.Select(c => c.Discount));
        Assert.Equal([450L, 225L, 112L], student.Courses.Select(c => c.Payable));
        Assert.Equal(student.TotalDiscount, student.Courses.Sum(c => c.Discount));
        Assert.Equal(student.TotalPayable, student.Courses.Sum(c => c.Payable));
    }

    [Fact]
    public async Task A_student_can_take_only_some_courses_of_the_program()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000, 20000, 30000);

        var response = await _api.AdmitRawAsync(new
        {
            name = "Partial Student",
            mobile = TestApi.NewMobile(),
            branchId = branch.Id,
            programId = program.Id,
            courseIds = new[] { program.Courses[0].Id, program.Courses[2].Id },
            discountPercent = 12.5,
        });

        var student = await response.ReadAsync<StudentDetailDto>(HttpStatusCode.Created);
        Assert.Equal(40000, student.TotalFee);
        Assert.Equal(5000, student.TotalDiscount);
        Assert.Equal(35000, student.TotalPayable);
        Assert.Equal(2, student.Courses.Count);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(100.01)]
    [InlineData(15.555)]
    public async Task Discount_outside_0_to_100_or_with_three_decimals_is_rejected(decimal discountPercent)
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(1000);

        var response = await _api.AdmitRawAsync(new
        {
            name = "Bad Discount",
            mobile = TestApi.NewMobile(),
            branchId = branch.Id,
            programId = program.Id,
            courseIds = program.Courses.Select(c => c.Id),
            discountPercent,
        });

        var problem = await response.ReadProblemAsync(HttpStatusCode.BadRequest);
        Assert.True(problem.Errors!.ContainsKey("discountPercent"));
    }

    [Fact]
    public async Task Discount_with_two_decimals_and_the_extremes_are_accepted()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);

        var twoDecimals = await _api.AdmitAsync(branch, program, discountPercent: 12.25m);
        Assert.Equal(1225, twoDecimals.TotalDiscount);

        var full = await _api.AdmitAsync(branch, program, discountPercent: 100);
        Assert.Equal(0, full.TotalPayable);
        Assert.Equal(0, full.Due);

        var none = await _api.AdmitAsync(branch, program, discountPercent: 0);
        Assert.Equal(10000, none.TotalPayable);
    }

    [Fact]
    public async Task Missing_or_malformed_fields_are_reported_per_field()
    {
        var response = await _api.AdmitRawAsync(new { name = "", mobile = "12345", courseIds = Array.Empty<long>() });

        var problem = await response.ReadProblemAsync(HttpStatusCode.BadRequest);
        Assert.Equal("validation_failed", problem.Code);
        foreach (var field in new[] { "name", "mobile", "branchId", "programId", "courseIds" })
        {
            Assert.True(problem.Errors!.ContainsKey(field), $"Expected an error for '{field}'.");
        }
    }

    [Fact]
    public async Task Unknown_branch_program_or_a_course_from_another_program_is_unprocessable()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(1000);
        var otherProgram = await _api.CreateProgramAsync(2000);

        var unknownBranch = await _api.AdmitRawAsync(new
        {
            name = "Student", mobile = TestApi.NewMobile(), branchId = 999999999, programId = program.Id,
            courseIds = program.Courses.Select(c => c.Id),
        });
        Assert.Equal("branch_not_found", (await unknownBranch.ReadProblemAsync(HttpStatusCode.UnprocessableEntity)).Code);

        var unknownProgram = await _api.AdmitRawAsync(new
        {
            name = "Student", mobile = TestApi.NewMobile(), branchId = branch.Id, programId = 999999999,
            courseIds = program.Courses.Select(c => c.Id),
        });
        Assert.Equal("program_not_found", (await unknownProgram.ReadProblemAsync(HttpStatusCode.UnprocessableEntity)).Code);

        var foreignCourse = await _api.AdmitRawAsync(new
        {
            name = "Student", mobile = TestApi.NewMobile(), branchId = branch.Id, programId = program.Id,
            courseIds = new[] { otherProgram.Courses[0].Id },
        });
        Assert.Equal("course_not_in_program", (await foreignCourse.ReadProblemAsync(HttpStatusCode.UnprocessableEntity)).Code);
    }

    [Fact]
    public async Task A_fee_change_after_admission_never_touches_students_already_admitted()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000, 5000);
        var before = await _api.AdmitAsync(branch, program, discountPercent: 15);
        await _api.PayAsync(before.Id, 2000, branch.Id);

        var patch = await _api.Client.PatchAsJsonAsync($"/courses/{program.Courses[0].Id}", new { fee = 99999 });
        patch.EnsureSuccessStatusCode();

        var unchanged = await _api.GetStudentAsync(before.Id);
        Assert.Equal(15000, unchanged.TotalFee);
        Assert.Equal(2250, unchanged.TotalDiscount);
        Assert.Equal(12750, unchanged.TotalPayable);
        Assert.Equal(10750, unchanged.Due);
        Assert.Equal([10000L, 5000L], unchanged.Courses.Select(c => c.Fee));

        // Someone admitted afterwards pays the new fee.
        var after = await _api.AdmitAsync(branch, program);
        Assert.Equal(99999 + 5000, after.TotalFee);
    }

    [Fact]
    public async Task The_same_mobile_cannot_be_admitted_to_the_same_program_twice_but_can_join_another()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(1000);
        var otherProgram = await _api.CreateProgramAsync(2000);
        var mobile = TestApi.NewMobile();

        var first = await _api.AdmitAsync(branch, program, mobile: mobile);

        var again = await _api.AdmitRawAsync(new
        {
            name = "Same Person", mobile = "+88" + mobile, branchId = branch.Id, programId = program.Id,
            courseIds = program.Courses.Select(c => c.Id),
        });
        var conflict = await again.ReadProblemAsync(HttpStatusCode.Conflict);
        Assert.Equal("student_already_admitted", conflict.Code);
        Assert.Contains($"#{first.Id}", conflict.Detail);

        var elsewhere = await _api.AdmitAsync(branch, otherProgram, mobile: mobile);
        Assert.NotEqual(first.Id, elsewhere.Id);
    }

    [Fact]
    public async Task Repeating_an_admission_with_the_same_idempotency_key_creates_one_student()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(1000);
        var key = Guid.NewGuid();
        var body = new
        {
            name = "Double Click", mobile = TestApi.NewMobile(), branchId = branch.Id, programId = program.Id,
            courseIds = program.Courses.Select(c => c.Id),
        };

        var first = await (await _api.AdmitRawAsync(body, key)).ReadAsync<StudentDetailDto>(HttpStatusCode.Created);
        var replayResponse = await _api.AdmitRawAsync(body, key);
        var replay = await replayResponse.ReadAsync<StudentDetailDto>(HttpStatusCode.OK);

        Assert.Equal(first.Id, replay.Id);
        Assert.Equal("true", replayResponse.Headers.GetValues("Idempotent-Replayed").Single());
    }

    [Fact]
    public async Task Student_list_shows_due_and_can_be_searched_by_part_of_name_or_mobile()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(10000);
        var marker = Guid.NewGuid().ToString("N")[..10];
        var mobile = TestApi.NewMobile();

        var student = await _api.AdmitAsync(branch, program, discountPercent: 10, mobile: mobile, name: $"Rahim {marker} Uddin");
        await _api.AdmitAsync(branch, program, name: "Somebody Else");
        await _api.PayAsync(student.Id, 4000, branch.Id);

        var byName = await _api.Client.GetAsync($"/students?search={marker.ToUpperInvariant()}");
        var found = Assert.Single(await byName.ReadAsync<List<StudentSummaryDto>>(HttpStatusCode.OK));
        Assert.Equal("1", byName.Headers.GetValues("X-Total-Count").Single());
        Assert.Equal(student.Id, found.Id);
        Assert.Equal(program.Name, found.ProgramName);
        Assert.Equal(branch.Name, found.BranchName);
        Assert.Equal(9000, found.TotalPayable);
        Assert.Equal(4000, found.TotalPaid);
        Assert.Equal(5000, found.Due);

        var byMobile = await _api.Client.GetAsync($"/students?search={mobile[3..]}");
        Assert.Contains(await byMobile.ReadAsync<List<StudentSummaryDto>>(HttpStatusCode.OK), s => s.Id == student.Id);

        // "%" and "_" are searched for literally - they must not behave as wildcards.
        var wildcard = await _api.Client.GetAsync("/students?search=%25_%25");
        Assert.Empty(await wildcard.ReadAsync<List<StudentSummaryDto>>(HttpStatusCode.OK));
    }

    [Fact]
    public async Task Student_list_is_paged_and_unknown_students_are_404()
    {
        var branch = await _api.CreateBranchAsync();
        var program = await _api.CreateProgramAsync(1000);
        var marker = Guid.NewGuid().ToString("N")[..10];
        for (var i = 0; i < 3; i++)
        {
            await _api.AdmitAsync(branch, program, name: $"Paged {marker} {i}");
        }

        var pageOne = await _api.Client.GetAsync($"/students?search={marker}&page=1&pageSize=2");
        Assert.Equal(2, (await pageOne.ReadAsync<List<StudentSummaryDto>>(HttpStatusCode.OK)).Count);
        Assert.Equal("3", pageOne.Headers.GetValues("X-Total-Count").Single());

        var pageTwo = await _api.Client.GetAsync($"/students?search={marker}&page=2&pageSize=2");
        Assert.Single(await pageTwo.ReadAsync<List<StudentSummaryDto>>(HttpStatusCode.OK));

        await (await _api.Client.GetAsync("/students?pageSize=0")).ReadProblemAsync(HttpStatusCode.BadRequest);
        await (await _api.Client.GetAsync("/students/999999999")).ReadProblemAsync(HttpStatusCode.NotFound);
    }
}
