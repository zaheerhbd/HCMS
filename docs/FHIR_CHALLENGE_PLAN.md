# FHIR Challenge — Claude Code Build Plan (inside HCMS)

**Demo day:** Dec 3, 2026 · **Repo:** github.com/zaheerhbd/HCMS · **Stack:** .NET 8 (Clean Architecture, **DataHandlers — no MediatR**, Firely SDK `Hl7.Fhir.R4`) + Angular 19 (standalone, lazy-loaded) + Azure (App Service + Static Web Apps)

> **Revision 2026-11-27** — aligned with HCMS rules: DataHandlers instead of MediatR/CQRS, secrets in user-secrets (dev) / App Service Application Settings (prod) instead of Key Vault, typed `/api/challenge/*` endpoints only (no YARP `/fhir/*` passthrough — it collides with HCMS's own `/fhir/R4/`), GET-only retries, validation inside the DataHandler, existing HCMS roles instead of a new "Practitioner" role, and an explicit data-ownership section.
>
> How to drive it: *"Read docs/FHIR_CHALLENGE_PLAN.md and execute Phase N. Stop at the acceptance criteria and show me the results."*
>
> UI prototype: [docs/fhir-challenge-prototype.html](fhir-challenge-prototype.html)
>
> **Status 2026-11-28:** Phases 0–7 built and tested (Phase 8 README done; video + prod deploy pending). Report: [fhir-challenge-report.html](fhir-challenge-report.html). Deviations from this plan are listed in [challenge-recon.md](challenge-recon.md) → "Adjustments".

---

## 0. Core architecture decision

The **Medblocks challenge server is the source of truth** for challenge patients. HCMS acts as a **backend-for-frontend (BFF)**:

```
Angular (Static Web Apps)
   │  HCMS JWT (existing auth/RBAC)
   ▼
HCMS API (App Service)  ── /api/challenge/*
   │  Bearer token from user-secrets (dev) / App Service Application Settings (prod)
   │  — never sent to the browser
   ▼
Medblocks FHIR R4 server
```

Why a server-side proxy instead of calling FHIR from Angular:
- The challenge bearer token stays server-side, so it never lands in the JS bundle.
- No CORS dependency on the sandbox.
- Batching, trimming and caching happen in one place, which helps the performance score.
- It reuses the existing auth, RBAC, logging, App Insights and tests, so the demo shows off the platform.

### 0a. Data ownership — two separate worlds (agreed 2026-11-27)

```
 HCMS screens (existing)            Challenge screens (new)
 /patients, /cases ...              /challenge/patients
        │                                   │
        ▼                                   ▼
  HCMS SQL database                 Medblocks FHIR server
```

| Action | Where it happens |
|---|---|
| View or search challenge patients | Read **live** from Medblocks. **Nothing is stored** in the HCMS DB |
| Create a patient on a challenge screen | **Only** on Medblocks |
| Edit a patient on a challenge screen | **Only** on Medblocks |
| Create or edit a patient on the normal HCMS screens | **Only** in the HCMS DB. HCMS patients are never pushed to Medblocks |
| "Open HCMS case" (optional, Phase 6) | **One-time copy** of one Medblocks patient into HCMS via the existing FHIR import. Afterwards the two records are independent: no sync in either direction |

There is no two-way sync before the demo. Post-challenge idea, out of scope for now: stamp the HCMS MRN onto the copied Medblocks patient as an `identifier` so the records can be matched later.

---

## 1. CLAUDE.md snippet (add to repo when Phase 0 starts)

```md
## FHIR Challenge module
- Plan: docs/FHIR_CHALLENGE_PLAN.md — follow phases in order.
- External FHIR server config: section "ChallengeFhir" (BaseUrl, BearerToken, TimeoutSeconds, DefaultPageSize).
  BearerToken comes from dotnet user-secrets locally and App Service Application Settings (`ChallengeFhir__BearerToken`) in prod.
  NEVER commit it, log it, or return it to the client.
- Use Firely SDK FhirClient over IHttpClientFactory (named client "ChallengeFhir"). No hand-rolled FHIR JSON.
- All challenge endpoints live under /api/challenge. Thin ChallengeController → IChallengePatientDataHandler (Application layer). No MediatR.
- Challenge data is NOT stored in the HCMS DB (except the explicit one-time "Open HCMS case" copy).
- Pagination: pass FHIR Bundle next links as opaque, base64url-encoded page tokens; validate decoded URL host == ChallengeFhir BaseUrl host (SSRF guard).
- Retries on GET only (never retry POST/PUT).
- Every new DataHandler method and calculator gets xUnit tests. Run `dotnet test` before declaring a phase done.
```

---

## 2. Config & secrets

Secrets stay wherever HCMS already keeps them: **dev = `dotnet user-secrets`**, **prod = Azure App Service Application Settings**. No Key Vault.

```jsonc
// appsettings.json (no secret here — the base URL is not secret)
"ChallengeFhir": {
  "BaseUrl": "https://challenge.fhir.medblocks.com/fhir/bQcNSs3BROTOK6HbQl81cMN1ox59GSlA",
  "TimeoutSeconds": 20,
  "DefaultPageSize": 20
}
```

```bash
# dev (local)
cd src/HCM.API
dotnet user-secrets set "ChallengeFhir:BearerToken" "<token>"

# prod (Azure App Service → Configuration → Application settings)
az webapp config appsettings set --name hcm-prod-api --resource-group <rg-name> \
  --settings ChallengeFhir__BearerToken="<token>"
```

The token's JWT `exp` is 1800467226 (around Jan 2027), so it covers the challenge. Rotate it afterward if the portal allows.

---

## 2a. FHIR REST API — you don't build it, you call it

The Medblocks server **already exposes** every endpoint. FHIR REST is a fixed convention, `{base}/{ResourceType}[/{id}]` plus standard HTTP verbs. The HCMS API forwards calls to `{base}` and attaches the bearer token.

```
{base} = https://challenge.fhir.medblocks.com/fhir/bQcNSs3BROTOK6HbQl81cMN1ox59GSlA
```

**Headers on every upstream call** (added by the HCMS API, server-side only)
```
Authorization: Bearer <token>
Accept:        application/fhir+json
Content-Type:  application/fhir+json     (POST/PUT)
Prefer:        return=representation     (POST/PUT → server echoes saved resource)
```

### Patient — Week 1

| Action | Method & URL | Body | Expected response |
|---|---|---|---|
| List (page 1) | `GET {base}/Patient?_count=20&_sort=family&_elements=name,gender,birthDate` | — | 200, `Bundle` (`searchset`) |
| Next page | `GET <Bundle.link[relation=next].url>` | — | 200, `Bundle`. Use the link exactly as returned |
| Search by name | `GET {base}/Patient?name={query}&_count=20` | — | 200, `Bundle` |
| Read one | `GET {base}/Patient/{id}` | — | 200, `Patient`; `ETag: W/"{versionId}"` |
| Create | `POST {base}/Patient` | Patient JSON **without** `id` | **201**, `Location: …/Patient/{id}/_history/1` |
| Update | `PUT {base}/Patient/{id}` + `If-Match: W/"{versionId}"` | Full Patient, **`id` equals the URL id** | 200 (412 if the version changed) |
| Delete (optional) | `DELETE {base}/Patient/{id}` | — | 200/204 (409 if referenced) |

Minimal create body:
```json
{
  "resourceType": "Patient",
  "name": [{ "use": "official", "family": "Khan", "given": ["Zaheer"] }],
  "gender": "male",
  "birthDate": "1985-04-12"
}
```
`gender` must be one of `male | female | other | unknown`. `birthDate` is `YYYY-MM-DD`, not a datetime.

**PUT is a full replace, not a patch.** Always GET first, change only name, gender and birthDate, then PUT the whole resource back. Otherwise you erase identifiers, telecom, address and so on.

### Patient detail — Week 2

| Data | Method & URL |
|---|---|
| Demographics | `GET {base}/Patient/{id}` |
| Vital signs | `GET {base}/Observation?patient={id}&category=vital-signs&_sort=-date&_count=100` |
| Active conditions | `GET {base}/Condition?patient={id}&clinical-status=active` |
| Active medications | `GET {base}/MedicationRequest?patient={id}&status=active` (check `MedicationStatement` in recon) |
| **All of the above in one call** | `POST {base}` with a `Bundle` of `type: "batch"`. Returns 200 and a `batch-response` with one entry per request, in order |

```json
{
  "resourceType": "Bundle",
  "type": "batch",
  "entry": [
    { "request": { "method": "GET", "url": "Patient/{id}" } },
    { "request": { "method": "GET", "url": "Observation?patient={id}&category=vital-signs&_sort=-date&_count=100" } },
    { "request": { "method": "GET", "url": "Condition?patient={id}&clinical-status=active" } },
    { "request": { "method": "GET", "url": "MedicationRequest?patient={id}&status=active" } }
  ]
}
```
Batch URLs are **relative**: no `{base}` and no leading `/`.

### HCMS route to FHIR call mapping

| Angular calls (HCMS API) | HCMS API calls (Medblocks) |
|---|---|
| `GET /api/challenge/patients?count=20` | `GET {base}/Patient?_count=20&_sort=family&_elements=...` |
| `GET /api/challenge/patients?pageToken=xyz` | `GET <decoded next link>` (host-checked) |
| `GET /api/challenge/patients?name=kh` | `GET {base}/Patient?name=kh&_count=20` |
| `GET /api/challenge/patients/{id}` | `GET {base}/Patient/{id}` |
| `POST /api/challenge/patients` | `POST {base}/Patient` → 201 |
| `PUT /api/challenge/patients/{id}` (with `If-Match`) | `GET {base}/Patient/{id}`, then `PUT {base}/Patient/{id}` with `If-Match` |
| `GET /api/challenge/patients/{id}/summary` | `POST {base}` batch (above) |
| `GET /api/challenge/patients/risk?pageToken=` | Patient page plus **one** vitals batch (Phase 4) |

In Firely terms: `SearchAsync<Patient>`, `ContinueAsync(bundle)`, `ReadAsync<Patient>`, `CreateAsync`, `UpdateAsync(p, versionAware: true)` and `TransactionAsync(batchBundle)`, built with `new TransactionBuilder(base, Bundle.BundleType.Batch)`.

### No transparent proxy (decision 2026-11-27)

The original plan's "Option B" (a YARP `/fhir/*` passthrough) is **dropped**. `/fhir/*` would capture HCMS's own FHIR server routes at `/fhir/R4/...`. Only the typed `/api/challenge/*` endpoints are built. If Network-tab proof of literal FHIR URLs is ever needed, mount a restricted passthrough at `/challenge-fhir/*` instead, not before the demo.

### Angular types
`npm i -D @types/fhir` and use `fhir4.Patient`, `fhir4.Bundle<…>` and so on wherever raw FHIR shapes appear in TypeScript. API DTOs returned by `/api/challenge` get small TS interfaces that mirror the C# DTOs.

### Verify in the Network tab
- Page load: `GET /api/challenge/patients?...` returns 200
- Typing in search, debounced at 300 ms: one call per pause, not per keystroke
- Create: `POST /api/challenge/patients` returns **201**
- Edit: `PUT /api/challenge/patients/{id}` returns 200
- Open patient: **one** `GET …/summary` call, which makes one FHIR batch upstream (shown in App Insights dependencies)

---

## Phase 0 — Recon (≈1 hr)

1. Map the HCMS pieces this module touches and write a short summary to `docs/challenge-recon.md`:
   - auth and roles
   - `IFhirDataHandler.ImportTransactionBundleAsync` and what bundle shape it expects (this matters for Phase 6)
   - the Angular shell, nav, and the `features/` lazy-route pattern
2. `scripts/challenge-probe.http` (the REST Client file reads the token from an env var or user-secrets, never inline). Record:
   - `GET /metadata`: FHIR version, supported search params, and whether `batch`, `_elements`, `_sort` and `_total` are supported
   - `GET /Patient?_count=5`: whether `link[next]` and `total` are present
   - whether `ETag`/`meta.versionId` come back
   - which Observation codes and categories exist in the seeded data, and whether meds are `MedicationRequest` or `MedicationStatement`
3. Write the findings to `docs/challenge-recon.md`. Later phases adapt to them.

**Acceptance:** the recon doc exists, and the probe returns 200s with real data.

---

## Phase 1 — Infrastructure: typed FHIR client (≈2 hrs)

**Application layer**
- `Interfaces/IChallengeFhirGateway`:
  - `SearchPatientsAsync(string? name, int count, string? pageToken)`
  - `GetPatientAsync(id)`, which returns the patient and its versionId
  - `CreatePatientAsync(Patient)`
  - `UpdatePatientAsync(Patient, string expectedVersionId)`, which sends `If-Match: W/"{v}"` and maps a 412 to `ConcurrencyConflictException`
  - `GetClinicalSummaryAsync(patientId)`, which sends one **batch** Bundle
  - `GetLatestVitalsForPatientsAsync(ids)`, which sends one batch (Phase 4)

**Infrastructure layer**
- `ChallengeFhirOptions` (BaseUrl, BearerToken, TimeoutSeconds, DefaultPageSize), bound from config and validated with `ValidateOnStart`. Startup fails fast if the token is missing **only when** the module is enabled.
- `BearerTokenHandler : DelegatingHandler`, which adds `Authorization: Bearer`.
- A named HttpClient `"ChallengeFhir"` using `Microsoft.Extensions.Http.Resilience` (new package):
  - retry on transient 5xx/408 for **GET only**; POST and PUT are never retried, to avoid creating duplicates
  - a timeout
- `ChallengeFhirGateway` wraps Firely `FhirClient` (`PreferredFormat = Json`, `ReturnPreference = Representation`).
- Page-token helper: base64url-encodes and decodes the next link, then checks the host against an allow-list.
- Log the request path and duration as an App Insights dependency. **Never log the token or PHI payloads.** Log entity IDs only.

**Tests:**
- the handler adds the header
- the page token round-trips
- a tampered host is rejected
- a 412 maps to the conflict exception (mock `HttpMessageHandler`)
- POST is not retried

**Acceptance:** an explicit integration test, skipped in CI, lists 5 real patients from the sandbox.

---

## Phase 2 — Week 1: Patient Management (≈5 hrs)

### API (`/api/challenge/patients`): thin `ChallengeController` → `IChallengePatientDataHandler`

| Verb | Route | DataHandler method | Notes |
|---|---|---|---|
| GET | `/?name=&count=20&pageToken=` | `SearchPatientsAsync` | Returns `{ items, nextPageToken, total? }`. Drop unsupported params per recon |
| GET | `/{id}` | `GetPatientAsync` | DTO plus `version`; also sets the ETag header |
| POST | `/` | `CreatePatientAsync` | 201 with Location |
| PUT | `/{id}` | `UpdatePatientAsync` | Requires `If-Match`/`version`. **409** ProblemDetails on conflict |

Register it in `DependencyInjection.cs` with `services.AddScoped<IChallengePatientDataHandler, ChallengePatientDataHandler>();`.

**DTO:** `{ id, version, givenNames[], family, gender, birthDate, displayName, age }`

**Mapping:** `ChallengePatientMapper` (DTO to Firely `Patient`). Update is a **read-modify-write**: fetch the current resource and change only name, gender and birthDate.

### Validation: inside the DataHandler (HCMS convention)
These checks throw `ValidationException`, which becomes 400 ProblemDetails with field errors:
- Family name is required, max 100 characters; at least one given name.
- `gender` must be one of `male`, `female`, `other`, `unknown`.
- `birthDate` is a valid date, **not in the future** (compared against `DateOnly.FromDateTime(UtcNow)`), and not before 1900-01-01.
- Unit tests cover every rule, including the today/tomorrow edge.

### Authorization
A `ChallengeAccess` policy on all `/api/challenge` routes, using **existing HCMS roles**:

| Role | Access |
|---|---|
| Admin, Supervisor, CareCoordinator, Clinician | Read and write |
| ReadOnly | Read only. Write buttons are hidden with `HasRoleDirective` and blocked server-side |

### Angular: `features/challenge` (standalone, lazy via `loadChildren`, Reactive Forms)
- Route `challenge/patients`, plus a nav item "FHIR Challenge" in the shell.
- **Patient list:**
  - table showing name, gender, DOB, age and risk badge (Phase 4)
  - search debounced at 300 ms
  - "Load more" driven by `nextPageToken`
  - skeleton rows, plus empty and error states
- **Create/Edit:** one reactive form in a **side drawer**, so the list stays visible.
  - The datepicker uses `max = today`, and gender is a `<select>` with the 4 codes.
  - Server 400 errors map to the matching form fields.
  - A 409 shows "Record changed by someone else" with a Reload button.
- State is component-level RxJS plus a small `ChallengePatientService`. No NgRx.
- Keyboard: `/` focuses search, `n` opens a new patient, `Enter` opens the selected row.

**Tests:**
- DataHandler tests with a mocked gateway
- WebApplicationFactory tests for 201, 400 and 409
- Angular unit tests for the validators

**Acceptance:** list, search, create, edit and paging work against the live sandbox, and an invalid gender or a future DOB is blocked on both client and server.

---

## Phase 3 — Week 2: Patient Detail / Clinical Summary (≈5 hrs)

### API: `GET /api/challenge/patients/{id}/summary`
This sends one **FHIR batch** request: Patient, vital-sign Observations, active Conditions and active MedicationRequests.

Fallbacks per recon:
- if batch isn't supported, use `Task.WhenAll` over 4 parallel calls
- if meds are stored as MedicationStatement, query that too
- if `clinical-status` search isn't supported, filter on the server

### Vital-sign extraction (Domain, pure and unit-tested)

| Vital | LOINC | Notes |
|---|---|---|
| Blood pressure | 85354-9 (also 55284-4) | Systolic **8480-6** and diastolic **8462-4** come from `component[]` |
| Heart rate | 8867-4 | /min |
| Respiratory rate | 9279-1 | /min |
| Body temperature | 8310-5 | Normalise °F to °C |
| SpO₂ | 59408-5, 2708-6 | % |

Match on **any** coding in `code.coding[]`. The output is the `latest` value per vital plus a `series` of the last ~10 readings for sparklines.

**Response DTO:** `{ demographics, vitals: { latest, series }, conditions[], medications[], news2 }`. It's cached in `IMemoryCache` for 30 s per patient, and the cache entry is removed on update.

### Angular: `challenge/patients/:id`, all on one screen
- **Header:** name, age/gender, DOB, an Edit button (same drawer) and the last-vitals timestamp.
- **Vitals strip:** 5 tiles, each with value, unit, out-of-range colour and a sparkline.
- **Two columns:** Active Conditions and Active Medications.
- **Desktop split view:** the list on the left and the detail on the right.

**Acceptance:** all 5 vitals, conditions and meds render from **one** API call, which makes one FHIR batch. A test asserts the gateway issues exactly one batch request.

---

## Phase 4 — Differentiator: "Ward Risk Board" (NEWS2) (≈4 hrs)

This is **decision support, not diagnosis**. The UI footnote names the RCP NEWS2 standard.

- `News2Calculator` (Domain, pure):
  - scores RR, SpO₂ (Scale 1), systolic BP, HR and temperature
  - consciousness and O₂ default to "Alert / air"; if inputs are missing, the result is marked **partial**
  - output: `{ total, band: Low|LowMedium|Medium|High, perParameter[], missing[], basedOnDate }`
  - **Table-driven xUnit tests for every band boundary, written before the implementation.**
- **List integration:** fetch the latest vitals for the current page in **one batch**, then compute a `risk` per row. Cache for 60 s.
- **UI:**
  - a risk badge per row
  - "Sort by risk", which sorts the current page; the UI says so honestly
  - a "High/Medium only" chip
  - a NEWS2 card with a per-parameter breakdown on the detail page
  - a stale-data flag when vitals are more than 24 h old

**Acceptance:** a 20-patient page with risk badges loads using ≤2 FHIR round trips.

---

## Phase 5 — Demo data seeding (≈2 hrs)

- `tools/ChallengeSeeder` console app posts a **transaction** Bundle of about 20 patients spanning every NEWS2 band. Each patient gets:
  - 5–10 vital Observations over a few days
  - 1–3 active Conditions (SNOMED)
  - 1–3 active MedicationRequests (RxNorm)
- Everything is tagged `meta.tag = {system: "urn:hcms:challenge", code: "demo-seed"}`, which makes the seeder idempotent: it checks for the tag before creating.
- The seeder targets **only** the configured tenant base URL. It reads the token from user-secrets, never from the command line.

---

## Phase 6 — Productization hook (optional, ≈2 hrs)

- **"Open HCMS case"** on the detail page makes a **one-time copy** of the patient into HCMS:
  - it converts the summary into the bundle shape `ImportTransactionBundleAsync` expects, as found in Phase 0 recon
  - it imports the bundle, then opens the new case
  - no sync afterwards, as described in §0a
  - shown only to roles that can create cases (CareCoordinator, Supervisor, Admin)
- **Copy handoff:** a plain-text SBAR block (vitals, NEWS2, problems, meds) for shift change.

---

## Phase 7 — Hardening, performance, deployment (≈3 hrs)

- **Performance:**
  - `_elements` on the list, plus next-link paging
  - batches for the detail view and the risk board
  - server cache with invalidation on write
  - response compression
  - lazy-loaded module, `OnPush`/signals and `trackBy` in Angular
  - App Insights dependency telemetry
- **Security:**
  - the token is only in user-secrets (dev) or App Service settings (prod)
  - the `ChallengeAccess` policy covers every route
  - page tokens are SSRF-guarded
  - no PHI in logs
- **Deploy:** the existing GitHub Actions workflows. Add the App Service setting `ChallengeFhir__BearerToken`.
- **Demo login:** a demo user with the existing `Clinician` or `CareCoordinator` role. Its credentials go in the submission, not the repo.
- **Smoke test:** a Playwright script for list, search, create, edit, open detail and risk sort.

---

## Phase 8 — Submission package (Dec 2)

- Public Static Web Apps URL plus demo credentials.
- A 3-minute backup video showing the problem, the risk board, one-click detail, create/edit with validation, and performance proof.
- README section "FHIR Challenge" covering the architecture diagram, the FHIR queries used and why, the NEWS2 disclaimer, and how to run it.

---

## Branching & schedule

- Branch `feature/fhir-challenge`, cut from `main` **after PR #6 merges**. Merge to `main` at the end of each day, since a merge triggers the prod deploy, so there is always a working public URL.

| Date | Phases |
|---|---|
| Fri Nov 27 | 0, 1, start 2 |
| Sat Nov 28 | Finish 2 (Week 1 done, deployed) |
| Sun Nov 29 | 3, 5 (seed data) |
| Mon Nov 30 | 4 (NEWS2 risk board) |
| Tue Dec 1 | 6 (optional), 7 |
| Wed Dec 2 | 8, plus rehearsal and a buffer |
| Thu Dec 3 | **Demo** |

---

## Ready-to-paste Claude Code prompts

1. `Read docs/FHIR_CHALLENGE_PLAN.md and CLAUDE.md. Execute Phase 0. Do not modify existing features. Report findings in docs/challenge-recon.md.`
2. `Execute Phase 1 using the recon findings. IHttpClientFactory + Firely FhirClient, GET-only retries. Add tests. Run dotnet test.`
3. `Execute Phase 2: ChallengeController + IChallengePatientDataHandler with in-handler validation and tests, then the Angular features/challenge module. Match the prototype in docs/fhir-challenge-prototype.html.`
4. `Execute Phase 3. Prove single round-trip with a test that asserts the gateway issues exactly one batch request.`
5. `Execute Phase 4. Write table-driven NEWS2 tests for every band boundary before the implementation.`
6. `Execute Phase 5 seeder targeting only the configured tenant base URL; make it idempotent via meta.tag.`
7. `Execute Phase 7 checklist and update the GitHub Actions workflow + README.`
