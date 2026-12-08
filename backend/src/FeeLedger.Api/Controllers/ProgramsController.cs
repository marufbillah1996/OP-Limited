using FeeLedger.Api.Contracts;
using FeeLedger.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace FeeLedger.Api.Controllers;

[ApiController]
[Produces("application/json")]
public sealed class ProgramsController(CatalogService catalog) : ControllerBase
{
    /// <summary>Create a program together with its courses.</summary>
    [HttpPost("programs")]
    [ProducesResponseType<ProgramDto>(StatusCodes.Status201Created)]
    public async Task<ActionResult<ProgramDto>> Create([FromBody] CreateProgramRequest request, CancellationToken ct)
    {
        var program = await catalog.CreateProgramAsync(request, ct);
        return Created($"/programs/{program.Id}", program);
    }

    /// <summary>All programs with their courses and current fees.</summary>
    [HttpGet("programs")]
    public async Task<ActionResult<IReadOnlyList<ProgramDto>>> List(CancellationToken ct) =>
        Ok(await catalog.ListProgramsAsync(ct));

    /// <summary>Change the current fee of a course. Students already admitted are not affected.</summary>
    [HttpPatch("courses/{courseId:long}")]
    public async Task<ActionResult<CourseDto>> UpdateCourse(long courseId, [FromBody] UpdateCourseRequest request, CancellationToken ct) =>
        Ok(await catalog.UpdateCourseFeeAsync(courseId, request, ct));
}
