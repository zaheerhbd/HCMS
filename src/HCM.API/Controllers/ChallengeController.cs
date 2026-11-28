using System.Security.Claims;
using HCM.Application.Challenge.DataHandlers;
using HCM.Application.Challenge.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HCM.API.Controllers;

/// <summary>
/// FHIR Challenge endpoints. HCMS acts as a backend-for-frontend for the external
/// (Medblocks) FHIR server: it adds the bearer token server-side, batches, caches
/// and computes NEWS2. Thin controller — all logic lives in the DataHandlers.
/// Reads: any authenticated role (incl. ReadOnly). Writes: clinical roles only.
/// </summary>
[ApiController]
[Route("api/challenge")]
[Authorize]
public class ChallengeController : ControllerBase
{
    // ── Role groups ──
    private const string WriterRoles = "Admin,Supervisor,CareCoordinator,Clinician";
    private const string CaseOpenerRoles = "Admin,Supervisor,CareCoordinator";
    private const string AdminRole = "Admin";
    private const int DefaultPageSize = 20;

    private readonly IChallengePatientDataHandler _patients;
    private readonly IChallengeCaseDataHandler _cases;

    public ChallengeController(IChallengePatientDataHandler patients, IChallengeCaseDataHandler cases)
    {
        _patients = patients;
        _cases = cases;
    }

    /// <summary>GET /api/challenge/patients — list page with NEWS2 risk per row.</summary>
    [HttpGet("patients")]
    public async Task<ActionResult<ChallengePatientPageDto>> Search(
        [FromQuery] string? name, [FromQuery] int count = DefaultPageSize, [FromQuery] string? pageToken = null, CancellationToken ct = default)
        => Ok(await _patients.SearchPatientsAsync(name, count, pageToken, ct));

    /// <summary>GET /api/challenge/patients/{id} — demographics; also sets ETag.</summary>
    [HttpGet("patients/{id}")]
    public async Task<ActionResult<ChallengePatientDto>> Get(string id, CancellationToken ct)
    {
        var patient = await _patients.GetPatientAsync(id, ct);
        Response.Headers.ETag = $"W/\"{patient.Version}\"";
        return Ok(patient);
    }

    /// <summary>POST /api/challenge/patients — create on the FHIR server; 201 + Location.</summary>
    [HttpPost("patients")]
    [Authorize(Roles = WriterRoles)]
    public async Task<ActionResult<ChallengePatientDto>> Create([FromBody] SaveChallengePatientRequest request, CancellationToken ct)
    {
        var created = await _patients.CreatePatientAsync(request, ct);
        Response.Headers.ETag = $"W/\"{created.Version}\"";
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }

    /// <summary>PUT /api/challenge/patients/{id} — update with If-Match (or body version); 409 on conflict.</summary>
    [HttpPut("patients/{id}")]
    [Authorize(Roles = WriterRoles)]
    public async Task<ActionResult<ChallengePatientDto>> Update(
        string id, [FromBody] SaveChallengePatientRequest request, [FromHeader(Name = "If-Match")] string? ifMatch, CancellationToken ct)
    {
        var updated = await _patients.UpdatePatientAsync(id, request, ifMatch, ct);
        Response.Headers.ETag = $"W/\"{updated.Version}\"";
        return Ok(updated);
    }

    /// <summary>GET /api/challenge/patients/{id}/summary — detail page data from ONE FHIR batch.</summary>
    [HttpGet("patients/{id}/summary")]
    public async Task<ActionResult<ChallengeSummaryDto>> Summary(string id, CancellationToken ct)
        => Ok(await _patients.GetSummaryAsync(id, ct));

    /// <summary>GET /api/challenge/patients/{id}/handoff — plain-text SBAR handoff.</summary>
    [HttpGet("patients/{id}/handoff")]
    [Produces("text/plain")]
    public async Task<IActionResult> Handoff(string id, CancellationToken ct)
        => Content(await _patients.GetHandoffTextAsync(id, ct), "text/plain; charset=utf-8");

    /// <summary>POST /api/challenge/patients/{id}/open-case — one-time copy into HCMS + new case.</summary>
    [HttpPost("patients/{id}/open-case")]
    [Authorize(Roles = CaseOpenerRoles)]
    public async Task<ActionResult<OpenHcmsCaseResultDto>> OpenCase(string id, CancellationToken ct)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId))
            return Unauthorized();
        return Ok(await _cases.OpenHcmsCaseAsync(id, userId, ct));
    }

    /// <summary>POST /api/challenge/seed — idempotent demo-data seed / vitals top-up (Admin).</summary>
    [HttpPost("seed")]
    [Authorize(Roles = AdminRole)]
    public async Task<ActionResult<ChallengeSeedResultDto>> Seed(CancellationToken ct)
        => Ok(await _patients.SeedDemoDataAsync(ct));
}
