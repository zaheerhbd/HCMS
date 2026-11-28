# FHIR Challenge: Phase 0 Recon

> Date: 2026-11-27 · Branch: `feature/fhir-challenge` · Plan: [FHIR_CHALLENGE_PLAN.md](FHIR_CHALLENGE_PLAN.md)
>
> All three parts are complete: Part A (the HCMS code), Part B (the capability statement) and Part C (the live data probe).

---

## Part A — HCMS code this module touches

### Auth & roles
- Roles are string constants in `HCM.Domain/Entities/Role.cs`: `Admin`, `Supervisor`, `CareCoordinator`, `Clinician`, `ReadOnly`.
- Authorization uses attributes, `[Authorize]` and `[Authorize(Roles = "Admin,Supervisor,CareCoordinator")]`. `Program.cs` calls a bare `AddAuthorization()` with **no named policies**.
  - **Decision:** to match the existing style, `ChallengeController` uses `[Authorize]` (all roles, including ReadOnly) on reads and `[Authorize(Roles = "Admin,Supervisor,CareCoordinator,Clinician")]` on writes. No new named policy is needed.

### Error handling (`HCM.API/Middleware/ExceptionHandlerMiddleware.cs`)
| Exception | HTTP |
|---|---|
| `FluentValidation.ValidationException` | 400 |
| `UnauthorizedAccessException` | 401 |
| `KeyNotFoundException` | 404 |
| anything else | 500 |

- Requests on paths that start with `/fhir` get an OperationOutcome; everything else gets ProblemDetails. `/api/challenge` therefore gets ProblemDetails.
- **Gap 1: no 409 mapping.** Phase 1/2 adds a `ConcurrencyConflictException` and maps it to **409**.
- **Gap 2:** 400 responses join all messages into one `detail` string, so there are **no per-field errors**. Phase 2 adds an `errors: { field: [messages] }` extension to the 400 ProblemDetails, so the drawer can show each error under its field. The existing `detail` is unchanged, so other clients aren't affected.
- Upstream failures (Firely `FhirOperationException`, timeouts) would currently become a generic 500. Phase 1 maps them to **502/504** with a friendly message.

### Existing FHIR import (relevant to Phase 6, "Open HCMS case")
- `IFhirDataHandler.ImportTransactionBundleAsync(bundleJson, importedBy)` → `FhirMappingService.ParseTransactionBundle`.
- It supports **only** `Patient`, `Encounter` (which becomes a case), `Appointment` and `Task`. **Observations, Conditions and MedicationRequests are not imported.**
- Patient rules: at least one name with **both** given and family, plus a valid `birthDate`. Gender maps Male/Female, and anything else becomes Other/Unknown.
- **Implication for Phase 6:** "Open HCMS case" builds a bundle with **Patient + Encounter** (with the case-assigned-to extension). It can carry a text summary of vitals, conditions and meds as the first case note. Importing clinical resources into HCMS would be new work, so it's out of scope.

### Infrastructure gaps (first use in Phase 1)
- No `AddHttpClient`, no `AddMemoryCache`, and no resilience package anywhere yet.
- `Hl7.Fhir.R4` 6.2.1 is already referenced, so Firely's `FhirClient` is available.

### Angular
- Lazy feature routes live in `app.routes.ts` as `loadChildren: () => import('./features/x/x.routes')`. The new `features/challenge/challenge.routes.ts` follows the same pattern.
- Nav items are an array in `shell/app-shell/app-shell.component.ts` (`label`, `icon`, `route`, optional `roles`). Add `{ label: 'FHIR Challenge', icon: 'monitor_heart', route: '/challenge' }`.
- `shared/directives/has-role.directive.ts` exists, for hiding the New and Edit buttons from ReadOnly users.
- `core/services/fhir.service.ts` is the existing service for HCMS's own `/fhir/R4`. The challenge gets its own `ChallengePatientService` under `/api/challenge`.
- `environment.ts` `apiUrl` = `http://localhost:5144/api`. Note that CLAUDE.md's "proxies /api → 5001" comment is stale.

---

## Part B — Sandbox capability statement (`GET /metadata`, no auth)

| Item | Finding |
|---|---|
| Server | **HAPI FHIR 8.8.1**, FHIR **4.0.1**, JSON supported |
| Auth | `/metadata` is public; data endpoints return **401** without the bearer token ✔ |
| System interactions | `transaction`, `history-system`. HAPI serves `batch` through the same root `POST` (to be confirmed in Part C) |
| Patient | read, vread, create, update, patch, delete, search. Search params include `name`, `family`, `given`, `gender`, `birthdate`, `_tag`, `_has` |
| Observation | full CRUD and search. Params include `patient`, `category`, `code`, `date`, `component-code` |
| Condition | full CRUD and search. Has `clinical-status` ✔, so no server-side filtering is needed |
| MedicationRequest | full CRUD and search. Has `status` ✔ |
| MedicationStatement | supported too. Which one holds the data is checked in Part C |
| `_sort`, `_elements`, `_count`, `_total`, `_summary=count` | standard HAPI features. Part C confirms they're honoured |

So far the plan's queries are all supported, and no fallbacks are expected.

---

## Part C — Live data probe (run 2026-11-27)

Run with `powershell -File scripts/challenge-probe.ps1`. It prints counts and codes only: no token, no demographics.

| Check | Result |
|---|---|
| Patient list | ✔ 200 · page size honoured · **total = 10 patients** · `_elements` honoured (SUBSETTED tag) |
| **Next-link scheme** | ⚠ HAPI emits **`http://`** next links. Following them gives a **301 to https, which drops the Authorization header**, so the result is 401. With the scheme rewritten to https, page 2 returns 200 |
| **Next link with `_sort`** | ⚠ When `_sort` is used **without `_total=accurate`**, HAPI returns **no next link at all**. With `_total=accurate` it does. `_offset` paging also works |
| Name search | ✔ `name=a` returns 2 · `name=smi` returns 0 (prefix match) |
| Read one | ✔ `ETag: W/"1"` header and `meta.versionId` = 1, so `If-Match` will work |
| Batch | ✔ `POST {base}` with `type: batch` returns 200, `batch-response`, and 4 × `200 OK`. **One round trip confirmed** |
| Observations | 2,078 total · **546 vital-signs** (also laboratory, survey, social-history) |
| Conditions | 319 total · **109 active** (`clinical-status` search works) |
| Medications | MedicationRequest 187 total · **34 active** · **MedicationStatement 0**, so only MedicationRequest is used |
| Patients with vitals | all 10 (22–85 vital-sign observations each) |

### Vital-sign coverage: the key finding

| NEWS2 input | LOINC | Observations in sandbox |
|---|---|---|
| Systolic / diastolic BP | 8480-6 / 8462-4, **as components** of panel 85354-9 | 76 ✔ |
| Heart rate | 8867-4 | plenty ✔ |
| Respiratory rate | 9279-1 | plenty ✔ |
| Temperature | 8310-5 **and 8331-1 (oral)** | 4 + 4 ⚠ sparse |
| SpO₂ | 59408-5 / 2708-6 | **1 + 1** ⚠ almost none |

Other vital-sign codes are present but not needed: BMI 39156-5/59576-9, height 8302-2, weight 29463-7, pain 72514-3.

- **Latest vitals per patient date from Feb 2025 to Mar 2026.** Every patient is more than 24 h stale against today (2026-11-27).
- So with the sandbox data alone, **NEWS2 would be "partial" for almost everyone** (no SpO₂, rarely a temperature) and **every row would show the stale flag**.

---

## Adjustments to the plan so far
1. Authorization uses role attributes rather than a named `ChallengeAccess` policy, matching the existing code.
2. Add a 409 mapping and a per-field `errors` extension to the existing middleware, additively.
3. Map upstream FHIR failures to 502/504 rather than 500.
4. Phase 6 imports only Patient + Encounter. The clinical summary goes in as a case note.
5. **Paging:** always send `_total=accurate` with `_sort`, otherwise there's no next link. The page-token helper **forces `https`** on next links, but only after checking the host matches the base URL. With 10 patients the cost of `_total` is negligible.
6. **Vitals extraction:** temperature accepts **8310-5 and 8331-1**. BP is read from the components (8480-6 and 8462-4) of panel 85354-9.
7. **Medications:** MedicationRequest only. MedicationStatement is empty.
8. **Phase 5 seeding moves from "nice to have" to essential.**
   - It adds recent, complete vitals (including SpO₂ and temperature) across every NEWS2 band.
   - Without it the risk board would be all partial and all stale.
   - The seeder writes **new demo patients** tagged `urn:hcms:challenge|demo-seed` and never modifies the 10 existing ones.
   - Suggestion: run Phase 5 straight after Phase 3.
9. **Stale and partial states** must look good in the UI, because the existing 10 patients will always show them.
10. **Found during build (2026-11-28): `_sort=family` loses rows.** Synthea patients have several names; HAPI joins on every name, applies the page limit, then removes duplicates, so page 1 of 20 returned 17 rows and 3 patients were never shown (23 of 26). `_sort=_id` pages correctly at every page size, so the gateway sorts by `_id` and the handler orders each page A–Z. The UI says "A–Z within each page".
11. **First request after start-up took ~17 s** (Firely model reflection). `ChallengeFhirWarmupService` now pre-loads it in the background; warm list calls take ~0.5–0.8 s.
