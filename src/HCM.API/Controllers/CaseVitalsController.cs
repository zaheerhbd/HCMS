using HCM.Application.CaseVitals.DataHandlers;
using HCM.Application.CaseVitals.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HCM.API.Controllers;

// Vital signs recorded against a case. Read-only: readings arrive through
// "Open HCMS case" (EHR Connect) or the demo seed. Same access as reading case notes.
[ApiController]
[Route("api/cases/{caseNumber}/vitals")]
[Authorize]
public class CaseVitalsController : ControllerBase
{
    private readonly ICaseVitalsDataHandler _handler;

    public CaseVitalsController(ICaseVitalsDataHandler handler) => _handler = handler;

    // Latest vitals, trends and NEWS2 for the case. 404 (ProblemDetails) for an unknown case.
    [HttpGet]
    public async Task<ActionResult<CaseVitalsDto>> GetVitals(string caseNumber, CancellationToken ct) =>
        Ok(await _handler.GetVitalsAsync(caseNumber, ct));
}
