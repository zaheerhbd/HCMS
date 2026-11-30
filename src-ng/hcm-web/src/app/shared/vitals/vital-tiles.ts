import { ChallengeVitals, News2, VitalTrend } from '../../core/models/challenge.models';

// Display helpers shared by EHR Connect (patient detail) and the case Vitals tab,
// so both show the same five tiles, NEWS2 bars and colours.

/** One vital tile: label, formatted value, NEWS2 points (null if not scored) and trend. */
export interface VitalTile { key: string; label: string; value: string | null; unit: string; points: number | null; trend: number[]; }

/** One NEWS2 parameter bar: short label and its points (null = not recorded). */
export interface News2Bar { label: string; points: number | null; }

// NEWS2 parameters in chart order, with their short labels
const NEWS2_ORDER: [string, string][] = [['RespiratoryRate', 'RR'], ['SpO2', 'SpO₂'], ['SystolicBp', 'Sys BP'], ['HeartRate', 'HR'], ['Temperature', 'Temp']];

// Longer names used when listing parameters that weren't recorded
const MISSING_NAMES: Record<string, string> = { RespiratoryRate: 'RR', SpO2: 'SpO₂', SystolicBp: 'systolic BP', HeartRate: 'HR', Temperature: 'temperature' };

/** Builds the five tiles (BP, HR, RR, Temp, SpO₂) from trends and the NEWS2 result. */
export function buildVitalTiles(vitals: ChallengeVitals, news2: News2 | null): VitalTile[] {
  const points = (parameter: string) => news2?.parameters.find(p => p.parameter === parameter)?.points ?? null;
  const format = (trend: VitalTrend, digits = 0) => trend.latest ? trend.latest.value.toFixed(digits) : null;
  const series = (trend: VitalTrend) => trend.series.map(v => v.value);
  const bp = vitals.systolic.latest && vitals.diastolic.latest ? `${format(vitals.systolic)}/${format(vitals.diastolic)}` : format(vitals.systolic);

  return [
    { key: 'bp', label: 'BP', value: bp, unit: 'mmHg', points: points('SystolicBp'), trend: series(vitals.systolic) },
    { key: 'hr', label: 'HR', value: format(vitals.heartRate), unit: '/min', points: points('HeartRate'), trend: series(vitals.heartRate) },
    { key: 'rr', label: 'RR', value: format(vitals.respiratoryRate), unit: '/min', points: points('RespiratoryRate'), trend: series(vitals.respiratoryRate) },
    { key: 'temp', label: 'Temp', value: format(vitals.temperature, 1), unit: '°C', points: points('Temperature'), trend: series(vitals.temperature) },
    { key: 'spo2', label: 'SpO₂', value: format(vitals.spO2), unit: '%', points: points('SpO2'), trend: series(vitals.spO2) },
  ];
}

/** NEWS2 parameter bars in chart order. */
export function buildNews2Bars(news2: News2 | null): News2Bar[] {
  return NEWS2_ORDER.map(([parameter, label]) => ({ label, points: news2?.parameters.find(p => p.parameter === parameter)?.points ?? null }));
}

/** CSS class for a NEWS2 points value: 3 = critical, 1–2 = abnormal. */
export function pointsClass(points: number | null): string {
  if (points === null) return '';
  return points >= 3 ? 'crit' : points >= 1 ? 'abn' : '';
}

/** CSS class for a NEWS2 band (or "none"). */
export function bandClass(news2: News2 | null): string {
  return news2 ? `band-${news2.band}` : 'band-none';
}

/** Human list of the parameters that weren't recorded, e.g. "RR, temperature". */
export function missingLabel(news2: News2): string {
  return news2.missing.map(m => MISSING_NAMES[m] ?? m).join(', ');
}
