using FeeLedger.Api.Common;
using FeeLedger.Api.Contracts;
using FeeLedger.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace FeeLedger.Api.Controllers;

[ApiController]
[Produces("application/json")]
public sealed class StudentsController(StudentService students, PaymentService payments) : ControllerBase
{
    public const string TotalCountHeader = "X-Total-Count";

    /// <summary>Admit a student. Returns the course-wise fee, discount and payable.</summary>
    [HttpPost("students")]
    [ProducesResponseType<StudentDetailDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<StudentDetailDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<StudentDetailDto>> Admit([FromBody] AdmitStudentRequest request, CancellationToken ct)
    {
        var result = await students.AdmitAsync(request, Idempotency.ReadKey(Request), ct);
        if (result.Replayed)
        {
            Response.Headers[Idempotency.ReplayedHeaderName] = "true";
            return Ok(result.Value);
        }

        return Created($"/students/{result.Value.Id}", result.Value);
    }

    /// <summary>
    /// All students with payable, paid and due. <c>search</c> matches part of a name or mobile number.
    /// The body is a plain array; the total number of matches is in the X-Total-Count header.
    /// </summary>
    [HttpGet("students")]
    public async Task<ActionResult<IReadOnlyList<StudentSummaryDto>>> List(
        [FromQuery] string? search,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = StudentService.DefaultPageSize,
        CancellationToken ct = default)
    {
        var result = await students.ListAsync(search, page, pageSize, ct);
        Response.Headers[TotalCountHeader] = result.TotalCount.ToString();
        return Ok(result.Items);
    }

    /// <summary>The full account of one student: courses, totals, payments and reversals.</summary>
    [HttpGet("students/{studentId:long}")]
    public async Task<ActionResult<StudentDetailDto>> Get(long studentId, CancellationToken ct) =>
        Ok(await students.GetAsync(studentId, ct));

    /// <summary>Receive a payment. 422 when the amount is more than the due.</summary>
    [HttpPost("students/{studentId:long}/payments")]
    [ProducesResponseType<PaymentReceiptDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<PaymentReceiptDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<PaymentReceiptDto>> ReceivePayment(long studentId, [FromBody] ReceivePaymentRequest request, CancellationToken ct)
    {
        var result = await payments.ReceiveAsync(studentId, request, Idempotency.ReadKey(Request), ct);
        if (result.Replayed)
        {
            Response.Headers[Idempotency.ReplayedHeaderName] = "true";
            return Ok(result.Value);
        }

        return Created($"/students/{studentId}", result.Value);
    }

    /// <summary>Reverse a payment. 409 when it has already been reversed.</summary>
    [HttpPost("payments/{paymentId:long}/reversal")]
    [ProducesResponseType<ReversalResultDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ReversalResultDto>(StatusCodes.Status200OK)]
    public async Task<ActionResult<ReversalResultDto>> ReversePayment(long paymentId, [FromBody] ReversePaymentRequest request, CancellationToken ct)
    {
        var result = await payments.ReverseAsync(paymentId, request, Idempotency.ReadKey(Request), ct);
        if (result.Replayed)
        {
            Response.Headers[Idempotency.ReplayedHeaderName] = "true";
            return Ok(result.Value);
        }

        return Created($"/students/{result.Value.StudentId}", result.Value);
    }
}
