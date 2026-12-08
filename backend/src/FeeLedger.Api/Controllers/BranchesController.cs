using FeeLedger.Api.Contracts;
using FeeLedger.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace FeeLedger.Api.Controllers;

[ApiController]
[Route("branches")]
[Produces("application/json")]
public sealed class BranchesController(CatalogService catalog, ReportService reports) : ControllerBase
{
    /// <summary>Create a branch. The server assigns its three-digit receipt code.</summary>
    [HttpPost]
    [ProducesResponseType<BranchDto>(StatusCodes.Status201Created)]
    public async Task<ActionResult<BranchDto>> Create([FromBody] CreateBranchRequest request, CancellationToken ct)
    {
        var branch = await catalog.CreateBranchAsync(request, ct);
        return Created($"/branches/{branch.Id}", branch);
    }

    /// <summary>All branches.</summary>
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<BranchDto>>> List(CancellationToken ct) =>
        Ok(await catalog.ListBranchesAsync(ct));

    /// <summary>Daily collection of a branch. <c>date</c> is a Bangladesh date (YYYY-MM-DD); it defaults to today.</summary>
    [HttpGet("{branchId:long}/collections")]
    public async Task<ActionResult<CollectionReportDto>> Collections(long branchId, [FromQuery] string? date, CancellationToken ct) =>
        Ok(await reports.GetDailyCollectionAsync(branchId, date, ct));

    /// <summary>Bonus: total due of the students admitted at a branch, grouped by program.</summary>
    [HttpGet("{branchId:long}/due-report")]
    public async Task<ActionResult<DueReportDto>> DueReport(long branchId, CancellationToken ct) =>
        Ok(await reports.GetDueReportAsync(branchId, ct));
}
