# HCMS — Healthcare Case Management System

A cloud-native, HIPAA-aligned **portfolio project**: care coordinators, clinicians and administrators manage patient cases from intake to discharge.
No real patient data is ever stored.

| Layer | Stack |
|---|---|
| API | .NET 8, ASP.NET Core, EF Core 8 (SQL Server), Clean Architecture with DataHandlers |
| Web | Angular 19 (standalone, lazy-loaded), Angular Material |
| Interop | FHIR R4 via the Firely SDK (`/fhir/R4/` server + FHIR Challenge client) |
| Cloud | Azure App Service (`hcm-prod-api`), Static Web Apps, Azure SQL, Blob Storage, App Insights |

More detail: [docs/architecture.md](docs/architecture.md) · status: [docs/project-status.md](docs/project-status.md) · features: [docs/feature-reference.md](docs/feature-reference.md)

---

## FHIR Challenge

A triage view inside HCMS for patients that live on an **external FHIR R4 server** (the Medblocks challenge sandbox).
Clinicians can list, search, create and edit patients there. They can open a one-screen clinical summary, and they can rank patients by **NEWS2** early-warning score.

- **Plan:** [docs/FHIR_CHALLENGE_PLAN.md](docs/FHIR_CHALLENGE_PLAN.md)
- **Recon findings:** [docs/challenge-recon.md](docs/challenge-recon.md)
- **Report:** [docs/fhir-challenge-report.html](docs/fhir-challenge-report.html)

### Architecture

```
Angular (Static Web Apps)  ──HCMS JWT──▶  HCMS API /api/challenge/*  ──Bearer token──▶  Medblocks FHIR R4 (HAPI)
                                          · validation · NEWS2 · cache       (token lives only on the server)
```

HCMS is a **backend-for-frontend**:
- The challenge token stays on the server: `dotnet user-secrets` in dev, the App Service setting `ChallengeFhir__BearerToken` in prod.
- The browser never sees the token, and the sandbox needs no CORS.
- Challenge data is **not stored** in the HCMS database. The only exception is the explicit, one-time **Open HCMS case** copy.

### FHIR queries used (and why)

| Screen action | HCMS endpoint | Upstream FHIR call |
|---|---|---|
| List / page | `GET /api/challenge/patients?count=20` | `GET Patient?_count=20&_sort=_id&_total=accurate&_elements=id,meta,name,gender,birthDate` + **one** vitals `batch` |
| Next page | `…?pageToken=…` | The server's own `next` link. It is host-checked and forced to https |
| Search | `…?name=kh` | `GET Patient?name=kh…` |
| Create | `POST /api/challenge/patients` | `POST Patient` → **201** |
| Edit | `PUT /api/challenge/patients/{id}` + `If-Match` | `GET Patient/{id}`, then `PUT` + `If-Match` (412 → **409**) |
| Detail | `GET /api/challenge/patients/{id}/summary` | **One** `batch`: Patient + vital-sign Observations + active Conditions + active MedicationRequests |
| Handoff | `GET …/{id}/handoff` | Served from the cached summary |
| Open HCMS case | `POST …/{id}/open-case` | Summary → HCMS patient + case + SBAR note |
| Demo data | `POST /api/challenge/seed` (Admin) | Idempotent `transaction` bundles with conditional creates |

Why these choices (details in the recon doc):

- **`_sort=_id`, not `family`.** HAPI drops rows when sorting on the multi-valued `name` parameter, so `family` sorting loses patients across pages. Each page is shown A–Z instead.
- **`_total=accurate`.** Without it, HAPI omits the `next` link on sorted searches.
- **Batch requests.** The detail view and the risk board each make a single round trip, whatever the page size.
- **Writes are never retried.** Only GETs retry, so a slow create can't create duplicate patients.

### NEWS2 disclaimer

The risk score follows the Royal College of Physicians **NEWS2** chart: respiration rate, SpO₂ (Scale 1), systolic BP, pulse and temperature.

- Consciousness (ACVPU) and supplemental oxygen are not recorded in the source data. They are assumed to be *Alert / room air*.
- Scores with missing inputs are marked **partial** (\*).
- Vitals older than 24 h are flagged ⏱.

**This is decision support for a portfolio demo, not a clinical device and not a diagnosis.**

### Run it locally

```powershell
# 1. API (reads ChallengeFhir:BaseUrl from appsettings.json)
cd src/HCM.API
dotnet user-secrets set "ChallengeFhir:BearerToken" "<challenge token>"
dotnet run --urls http://localhost:5144

# 2. Web
cd src-ng/hcm-web
npm ci
npx ng serve        # http://localhost:4200 → sidebar "FHIR Challenge"

# 3. Optional: seed demo patients (Admin) and smoke-test
$env:HCMS_USER="admin"; $env:HCMS_PASSWORD="<admin password>"; $env:SEED="1"; node scripts/challenge-smoke.mjs
```

Tests:
- `dotnet test` runs the unit and API tests.
- The live-sandbox tests run only when `CHALLENGE_FHIR_LIVE_TOKEN` is set.
- `npx ng test --watch=false` runs the Angular tests.
