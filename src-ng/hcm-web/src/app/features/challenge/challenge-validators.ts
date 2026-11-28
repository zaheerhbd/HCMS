import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';
import { FHIR_GENDERS } from '../../core/models/challenge.models';

// ── Client-side rules mirroring ChallengePatientDataHandler (server is authoritative) ──

export const MAX_NAME_LENGTH = 100;
export const EARLIEST_BIRTH_DATE = '1900-01-01';

/** Today as YYYY-MM-DD in the user's local calendar (used for the date picker max). */
export function todayIso(now: Date = new Date()): string {
  const month = String(now.getMonth() + 1).padStart(2, '0');
  const day = String(now.getDate()).padStart(2, '0');
  return `${now.getFullYear()}-${month}-${day}`;
}

/** Fails with { fhirGender } unless the value is male | female | other | unknown. */
export const fhirGenderValidator: ValidatorFn = (control: AbstractControl): ValidationErrors | null =>
  !control.value || (FHIR_GENDERS as readonly string[]).includes(control.value) ? null : { fhirGender: true };

/**
 * Birth-date rules: valid YYYY-MM-DD, not after today, not before 1900-01-01.
 * Returns { dateFormat } | { futureDate } | { tooOld } | null. Empty values are left to `required`.
 */
export function birthDateValidator(today: () => string = () => todayIso()): ValidatorFn {
  return (control: AbstractControl): ValidationErrors | null => {
    const value: string = control.value ?? '';
    if (!value) return null;
    if (!isValidIsoDate(value)) return { dateFormat: true };
    if (value > today()) return { futureDate: true };
    if (value < EARLIEST_BIRTH_DATE) return { tooOld: true };
    return null;
  };
}

/** Fails with { required } when the space-separated given names are blank. */
export const givenNamesValidator: ValidatorFn = (control: AbstractControl): ValidationErrors | null =>
  splitGivenNames(control.value).length === 0 ? { required: true } : null;

/** "Amara  Grace " → ["Amara", "Grace"]. */
export function splitGivenNames(value: string | null | undefined): string[] {
  return (value ?? '').split(/\s+/).map(part => part.trim()).filter(part => part.length > 0);
}

// True for a real calendar date in YYYY-MM-DD form (rejects 1985-02-30)
function isValidIsoDate(value: string): boolean {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(value)) return false;
  const [year, month, day] = value.split('-').map(Number);
  const date = new Date(Date.UTC(year, month - 1, day));
  return date.getUTCFullYear() === year && date.getUTCMonth() === month - 1 && date.getUTCDate() === day;
}
