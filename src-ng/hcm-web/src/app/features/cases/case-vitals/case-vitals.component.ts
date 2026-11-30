import { ChangeDetectionStrategy, Component, OnChanges, computed, inject, input, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { MatButtonModule } from '@angular/material/button';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { CaseService } from '../services/case.service';
import { BAND_LABEL, CaseVitals, ChallengeVitals, VitalTrend } from '../../../core/models/challenge.models';
import { SparklineComponent } from '../../../shared/vitals/sparkline.component';
import { bandClass, buildNews2Bars, buildVitalTiles, missingLabel, pointsClass } from '../../../shared/vitals/vital-tiles';

/** One row of the readings table: everything measured at one time. */
interface ReadingRow { at: string; bp: string; hr: string; rr: string; temp: string; spo2: string; }

// How many measurement times the table shows (newest first)
const TABLE_ROWS = 10;

// Friendlier names for the stored source values
const SOURCE_LABEL: Record<string, string> = { 'EHR Connect': 'Copied from EHR Connect', 'Demo seed': 'Demo data' };

/** Vitals tab on the case page: latest values with trends, NEWS2, and a readings table. */
@Component({
  selector: 'app-case-vitals',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, MatButtonModule, MatProgressBarModule, SparklineComponent],
  templateUrl: './case-vitals.component.html',
  styleUrl: './case-vitals.component.scss'
})
export class CaseVitalsComponent implements OnChanges {
  private readonly caseService = inject(CaseService);

  readonly caseNumber = input.required<string>();

  readonly data = signal<CaseVitals | null>(null);
  readonly loading = signal(true);
  readonly error = signal<string | null>(null);

  readonly bandLabel = BAND_LABEL;
  readonly pointsClass = pointsClass;
  readonly bandClass = bandClass;
  readonly missingLabel = missingLabel;

  readonly tiles = computed(() => {
    const data = this.data();
    return data ? buildVitalTiles(data.vitals, data.news2) : [];
  });

  readonly news2Bars = computed(() => buildNews2Bars(this.data()?.news2 ?? null));

  readonly sourceLabels = computed(() => (this.data()?.sources ?? []).map(source => SOURCE_LABEL[source] ?? source));

  readonly rows = computed(() => {
    const data = this.data();
    return data ? buildReadingRows(data.vitals) : [];
  });

  ngOnChanges(): void {
    this.load();
  }

  load(): void {
    this.loading.set(true);
    this.error.set(null);
    this.caseService.getVitals(this.caseNumber()).subscribe({
      next: data => { this.data.set(data); this.loading.set(false); },
      error: () => { this.loading.set(false); this.error.set('Vitals could not be loaded. Check your connection and try again.'); }
    });
  }
}

// Groups the per-vital trends into one row per measurement time, newest first
function buildReadingRows(vitals: ChallengeVitals): ReadingRow[] {
  const byTime = new Map<string, Partial<Record<keyof ChallengeVitals, number>>>();
  const collect = (key: keyof ChallengeVitals, trend: VitalTrend) => {
    for (const reading of trend.series) {
      const row = byTime.get(reading.effectiveAt) ?? {};
      row[key] = reading.value;
      byTime.set(reading.effectiveAt, row);
    }
  };
  (Object.keys(vitals) as (keyof ChallengeVitals)[]).forEach(key => collect(key, vitals[key]));

  const show = (value: number | undefined, digits = 0) => value === undefined ? '—' : value.toFixed(digits);
  return [...byTime.entries()]
    .sort(([a], [b]) => b.localeCompare(a))
    .slice(0, TABLE_ROWS)
    .map(([at, v]) => ({
      at,
      bp: v.systolic === undefined ? '—' : `${show(v.systolic)}/${show(v.diastolic)}`,
      hr: show(v.heartRate),
      rr: show(v.respiratoryRate),
      temp: show(v.temperature, 1),
      spo2: show(v.spO2)
    }));
}
