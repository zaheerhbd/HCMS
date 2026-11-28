import { ChangeDetectionStrategy, Component, OnChanges, computed, inject, input, output, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Router } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ChallengeService } from '../../../core/services/challenge.service';
import { BAND_LABEL, ChallengePatient, ChallengeSummary, News2, VitalTrend } from '../../../core/models/challenge.models';
import { HasRoleDirective } from '../../../shared/directives/has-role.directive';
import { SparklineComponent } from '../sparkline/sparkline.component';

/** One vital tile: label, formatted value, NEWS2 points (null if not scored) and trend. */
interface VitalTile { key: string; label: string; value: string | null; unit: string; points: number | null; trend: number[]; }

/**
 * Clinical summary for one patient — everything on one screen, loaded with ONE API call
 * (which the API serves with ONE FHIR batch request).
 */
@Component({
  selector: 'app-challenge-patient-detail',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, MatButtonModule, MatIconModule, MatTooltipModule, HasRoleDirective, SparklineComponent],
  templateUrl: './challenge-patient-detail.component.html',
  styleUrl: './challenge-patient-detail.component.scss'
})
export class ChallengePatientDetailComponent implements OnChanges {
  private readonly api = inject(ChallengeService);
  private readonly snack = inject(MatSnackBar);
  private readonly router = inject(Router);

  readonly patientId = input.required<string>();
  /** Bumped by the parent after a save to force a reload. */
  readonly refresh = input(0);
  readonly edit = output<ChallengePatient>();

  readonly summary = signal<ChallengeSummary | null>(null);
  readonly loading = signal(true);
  readonly error = signal<string | null>(null);
  readonly openingCase = signal(false);

  readonly bandLabel = BAND_LABEL;
  readonly writerRoles = ['Admin', 'Supervisor', 'CareCoordinator', 'Clinician'];
  readonly caseRoles = ['Admin', 'Supervisor', 'CareCoordinator'];

  /** Five tiles: BP, HR, RR, Temp, SpO₂ with their NEWS2 points. */
  readonly tiles = computed<VitalTile[]>(() => {
    const summary = this.summary();
    if (!summary) return [];
    const vitals = summary.vitals;
    const points = (parameter: string) => summary.news2?.parameters.find(p => p.parameter === parameter)?.points ?? null;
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
  });

  /** NEWS2 parameter bars in chart order. */
  readonly news2Bars = computed(() => {
    const news2 = this.summary()?.news2;
    const order: [string, string][] = [['RespiratoryRate', 'RR'], ['SpO2', 'SpO₂'], ['SystolicBp', 'Sys BP'], ['HeartRate', 'HR'], ['Temperature', 'Temp']];
    return order.map(([parameter, label]) => ({ label, points: news2?.parameters.find(p => p.parameter === parameter)?.points ?? null }));
  });

  ngOnChanges(): void {
    this.load();
  }

  /** Loads the summary (one API call). */
  load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.api.summary(this.patientId()).subscribe({
      next: summary => { this.summary.set(summary); this.loading.set(false); },
      error: (error: HttpErrorResponse) => {
        this.loading.set(false);
        this.error.set(error.status === 404 ? 'This patient no longer exists on the FHIR server.' : 'Couldn\'t load the clinical summary.');
      }
    });
  }

  /** Copies the SBAR handoff text to the clipboard. */
  copyHandoff(): void {
    this.api.handoff(this.patientId()).subscribe({
      next: text => navigator.clipboard.writeText(text).then(
        () => this.snack.open('Handoff copied to clipboard', 'OK', { duration: 2500 }),
        () => this.snack.open('Clipboard not available in this browser', 'OK', { duration: 3000 })),
      error: () => this.snack.open('Couldn\'t build the handoff', 'OK', { duration: 3000 })
    });
  }

  /** One-time copy into HCMS + new case, then offers to open it. */
  openHcmsCase(): void {
    this.openingCase.set(true);
    this.api.openCase(this.patientId()).subscribe({
      next: result => {
        this.openingCase.set(false);
        const who = result.patientAlreadyExisted ? `existing patient ${result.mrn}` : `new patient ${result.mrn}`;
        this.snack.open(`Opened ${result.caseNumber} for ${who}`, 'View case', { duration: 8000 })
          .onAction().subscribe(() => this.router.navigate(['/cases', result.caseNumber]));
      },
      error: () => { this.openingCase.set(false); this.snack.open('Couldn\'t open an HCMS case', 'OK', { duration: 3000 }); }
    });
  }

  /** CSS class for a NEWS2 points value. */
  pointsClass(points: number | null): string {
    if (points === null) return '';
    return points >= 3 ? 'crit' : points >= 1 ? 'abn' : '';
  }

  /** CSS class for a band (or "none"). */
  bandClass(news2: News2 | null): string {
    return news2 ? `band-${news2.band}` : 'band-none';
  }

  /** Human label for missing parameters. */
  missingLabel(news2: News2): string {
    const names: Record<string, string> = { RespiratoryRate: 'RR', SpO2: 'SpO₂', SystolicBp: 'systolic BP', HeartRate: 'HR', Temperature: 'temperature' };
    return news2.missing.map(m => names[m] ?? m).join(', ');
  }
}
