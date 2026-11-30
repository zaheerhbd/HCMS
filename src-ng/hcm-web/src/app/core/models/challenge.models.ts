// ── FHIR Challenge API models ──────────────────────────────────────────────────
// Mirror of src/HCM.Application/Challenge/DTOs/ChallengeDtos.cs (camelCase JSON).

export type FhirGender = 'male' | 'female' | 'other' | 'unknown';
export type News2Band = 'Low' | 'LowMedium' | 'Medium' | 'High';

export const FHIR_GENDERS: readonly FhirGender[] = ['male', 'female', 'other', 'unknown'];

export interface ChallengePatient {
  id: string;
  version: string;
  givenNames: string[];
  family: string;
  gender: FhirGender | null;
  birthDate: string | null;   // YYYY-MM-DD
  displayName: string;
  age: number | null;
}

export interface News2Parameter {
  parameter: 'RespiratoryRate' | 'SpO2' | 'SystolicBp' | 'HeartRate' | 'Temperature';
  value: number;
  points: number;
}

export interface News2 {
  total: number;
  band: News2Band;
  parameters: News2Parameter[];
  missing: string[];
  isPartial: boolean;
  basedOn: string | null;
  isStale: boolean;
}

export interface ChallengePatientListItem {
  patient: ChallengePatient;
  risk: News2 | null;
  lastVitalsAt: string | null;
}

export interface ChallengePatientPage {
  items: ChallengePatientListItem[];
  nextPageToken: string | null;
  total: number | null;
}

export interface SaveChallengePatient {
  givenNames: string[];
  family: string;
  gender: FhirGender;
  birthDate: string;
  version?: string;
}

export interface VitalValue { value: number; unit: string; effectiveAt: string; }
export interface VitalTrend { latest: VitalValue | null; series: VitalValue[]; }

export interface ChallengeVitals {
  systolic: VitalTrend;
  diastolic: VitalTrend;
  heartRate: VitalTrend;
  respiratoryRate: VitalTrend;
  temperature: VitalTrend;
  spO2: VitalTrend;
}

export interface ChallengeCondition { display: string; code: string | null; onset: string | null; severity: string | null; }
export interface ChallengeMedication { name: string; dosageText: string | null; authoredOn: string | null; requester: string | null; }

export interface ChallengeSummary {
  demographics: ChallengePatient;
  vitals: ChallengeVitals;
  conditions: ChallengeCondition[];
  medications: ChallengeMedication[];
  news2: News2 | null;
  lastVitalsAt: string | null;
}

export interface OpenHcmsCaseResult { mrn: string; caseNumber: string; patientAlreadyExisted: boolean; vitalsCopied: number; }

/** Vitals stored on an HCMS case (GET /api/cases/{caseNumber}/vitals). */
export interface CaseVitals {
  vitals: ChallengeVitals;
  news2: News2 | null;
  lastVitalsAt: string | null;
  readingCount: number;
  sources: string[];
}

/** RFC 7807 body as serialised by ExceptionHandlerMiddleware (PascalCase core + camelCase errors). */
export interface ChallengeProblem {
  Title?: string; title?: string;
  Detail?: string; detail?: string;
  errors?: Record<string, string[]>;
}

/** Friendly band labels and the order used by "Sort by risk". */
export const BAND_LABEL: Record<News2Band, string> = { Low: 'Low', LowMedium: 'Low-med', Medium: 'Medium', High: 'High' };
export const BAND_RANK: Record<News2Band, number> = { High: 4, Medium: 3, LowMedium: 2, Low: 1 };
