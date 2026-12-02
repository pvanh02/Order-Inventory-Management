using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OrderInventory.Api.Security;
using OrderInventory.Application.Reporting;

namespace OrderInventory.Api.Controllers;

[ApiController]
[Route("api/v1/reports")]
[Authorize(Roles = "Admin")]
[ProducesResponseType<ProblemDetails>(401)]
[ProducesResponseType<ProblemDetails>(403)]
[ProducesResponseType<ValidationProblemDetails>(400)]
[ProducesResponseType<ProblemDetails>(409)]
[ProducesResponseType<ProblemDetails>(500)]
public sealed class ReportsController(RevenueReadService reports) : ControllerBase
{
    [HttpGet("revenue/daily")]
    [ProducesResponseType<RevenueReport>(200)]
    public async Task<ActionResult<RevenueReport>> Daily([FromQuery] RevenueQuery query, CancellationToken ct) =>
        Ok(await reports.RevenueAsync(CurrentActor.Get(User), query, false, ct));
    [HttpGet("revenue/monthly")]
    [ProducesResponseType<RevenueReport>(200)]
    public async Task<ActionResult<RevenueReport>> Monthly([FromQuery] RevenueQuery query, CancellationToken ct) =>
        Ok(await reports.RevenueAsync(CurrentActor.Get(User), query, true, ct));
    [HttpGet("top-products")]
    [ProducesResponseType<TopProductsReport>(200)]
    public async Task<ActionResult<TopProductsReport>> Top([FromQuery] TopProductsQuery query, CancellationToken ct) =>
        Ok(await reports.TopAsync(CurrentActor.Get(User), query, ct));
}
