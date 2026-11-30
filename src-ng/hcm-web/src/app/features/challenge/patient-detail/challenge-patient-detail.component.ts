import { ChangeDetectionStrategy, Component, OnChanges, computed, inject, input, output, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { Router } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatSnackBar } from '@angular/material/snack-bar';
import { ChallengeService } from '../../../core/services/challenge.service';
import { BAND_LABEL, ChallengePatient, ChallengeSummary, News2 } from '../../../core/models/challenge.models';
import { VitalTile, bandClass, buildNews2Bars, buildVitalTiles, missingLabel, pointsClass } from '../../../shared/vitals/vital-tiles';
import { HasRoleDirective } from '../../../shared/directives/has-role.directive';
import { SparklineComponent } from '../../../shared/vitals/sparkline.component';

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
    return summary ? buildVitalTiles(summary.vitals, summary.news2) : [];
  });

  /** NEWS2 parameter bars in chart order. */
  readonly news2Bars = computed(() => buildNews2Bars(this.summary()?.news2 ?? null));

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
        const vitals = result.vitalsCopied ? ` with ${result.vitalsCopied} vital-sign readings` : '';
        this.snack.open(`Opened ${result.caseNumber} for ${who}${vitals}`, 'View case', { duration: 8000 })
          .onAction().subscribe(() => this.router.navigate(['/cases', result.caseNumber]));
      },
      error: () => { this.openingCase.set(false); this.snack.open('Couldn\'t open an HCMS case', 'OK', { duration: 3000 }); }
    });
  }

  /** CSS class for a NEWS2 points value. */
  pointsClass(points: number | null): string { return pointsClass(points); }

  /** CSS class for a band (or "none"). */
  bandClass(news2: News2 | null): string { return bandClass(news2); }

  /** Human label for missing parameters. */
  missingLabel(news2: News2): string { return missingLabel(news2); }
}
