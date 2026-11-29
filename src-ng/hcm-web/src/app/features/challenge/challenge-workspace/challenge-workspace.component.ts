import { ChangeDetectionStrategy, Component, DestroyRef, ElementRef, HostListener, OnInit, ViewChild, computed, effect, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { DatePipe } from '@angular/common';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { HttpErrorResponse } from '@angular/common/http';
import { debounceTime, distinctUntilChanged } from 'rxjs';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { ChallengeService } from '../../../core/services/challenge.service';
import { BAND_LABEL, BAND_RANK, ChallengePatient, ChallengePatientListItem } from '../../../core/models/challenge.models';
import { HasRoleDirective } from '../../../shared/directives/has-role.directive';
import { AuthService } from '../../../core/services/auth.service';
import { ChallengePatientDetailComponent } from '../patient-detail/challenge-patient-detail.component';
import { ChallengePatientFormComponent } from '../patient-form/challenge-patient-form.component';

const PAGE_SIZE = 20;
const SEARCH_DEBOUNCE_MS = 300;

/**
 * FHIR Challenge workspace: patient list (search, paging, NEWS2 risk) on the left,
 * clinical summary on the right, create/edit in a side drawer — all on one screen.
 * Route: /challenge/patients?id=… (the query param binds to the `id` input).
 */
@Component({
  selector: 'app-challenge-workspace',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [DatePipe, ReactiveFormsModule, MatButtonModule, MatIconModule, MatTooltipModule, MatSnackBarModule,
            HasRoleDirective, ChallengePatientDetailComponent, ChallengePatientFormComponent],
  templateUrl: './challenge-workspace.component.html',
  styleUrl: './challenge-workspace.component.scss'
})
export class ChallengeWorkspaceComponent implements OnInit {
  private readonly api = inject(ChallengeService);
  private readonly router = inject(Router);
  private readonly snack = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);
  private readonly auth = inject(AuthService);

  /** Selected patient id from the query string (/challenge/patients?id=…). */
  readonly id = input<string | undefined>();

  @ViewChild('searchBox') searchBox?: ElementRef<HTMLInputElement>;

  readonly search = new FormControl('', { nonNullable: true });
  readonly writerRoles = ['Admin', 'Supervisor', 'CareCoordinator', 'Clinician'];
  readonly bandLabel = BAND_LABEL;

  // ── List state ──
  readonly rows = signal<ChallengePatientListItem[]>([]);
  readonly nextPageToken = signal<string | null>(null);
  readonly total = signal<number | null>(null);
  readonly loading = signal(false);
  readonly loadingMore = signal(false);
  readonly listError = signal<string | null>(null);
  readonly sortByRisk = signal(false);
  readonly highMediumOnly = signal(false);
  readonly cursor = signal(-1);

  // ── Drawer & detail state ──
  readonly drawerOpen = signal(false);
  readonly editing = signal<ChallengePatient | null>(null);
  readonly detailRefresh = signal(0);

  /** Rows after the risk filter and optional risk sort (current pages only). */
  readonly visibleRows = computed(() => {
    let rows = this.rows();
    if (this.highMediumOnly()) rows = rows.filter(row => row.risk?.band === 'High' || row.risk?.band === 'Medium');
    if (this.sortByRisk()) {
      rows = [...rows].sort((a, b) =>
        (b.risk ? BAND_RANK[b.risk.band] : 0) - (a.risk ? BAND_RANK[a.risk.band] : 0) || (b.risk?.total ?? -1) - (a.risk?.total ?? -1));
    }
    return rows;
  });

  constructor() {
    // Keep the keyboard cursor on the selected row when the route changes
    effect(() => {
      const selected = this.id();
      const index = this.visibleRows().findIndex(row => row.patient.id === selected);
      if (index >= 0) this.cursor.set(index);
    }, { allowSignalWrites: true });
  }

  ngOnInit(): void {
    this.load();
    this.search.valueChanges
      .pipe(debounceTime(SEARCH_DEBOUNCE_MS), distinctUntilChanged(), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.load());
  }

  /** Loads page 1 for the current search text. */
  load(): void {
    this.loading.set(true);
    this.listError.set(null);
    this.api.search(this.search.value, PAGE_SIZE).subscribe({
      next: page => {
        this.rows.set(page.items);
        this.nextPageToken.set(page.nextPageToken);
        this.total.set(page.total);
        this.loading.set(false);
      },
      error: (error: HttpErrorResponse) => { this.loading.set(false); this.listError.set(this.describe(error)); }
    });
  }

  /** Appends the next page using the server's opaque page token. */
  loadMore(): void {
    const token = this.nextPageToken();
    if (!token || this.loadingMore()) return;
    this.loadingMore.set(true);
    this.api.search(null, PAGE_SIZE, token).subscribe({
      next: page => {
        this.rows.update(rows => [...rows, ...page.items]);
        this.nextPageToken.set(page.nextPageToken);
        this.loadingMore.set(false);
      },
      error: (error: HttpErrorResponse) => {
        this.loadingMore.set(false);
        this.snack.open(error.status === 400 ? 'The list changed — reloading.' : 'Couldn\'t load more patients.', 'OK', { duration: 3000 });
        if (error.status === 400) this.load();
      }
    });
  }

  /** Opens a patient in the detail pane (updates the URL). */
  select(patientId: string): void {
    this.router.navigate(['/fhir-connect/patients'], { queryParams: { id: patientId } });
  }

  openNew(): void { this.editing.set(null); this.drawerOpen.set(true); }
  openEdit(patient: ChallengePatient): void { this.editing.set(patient); this.drawerOpen.set(true); }
  closeDrawer(): void { this.drawerOpen.set(false); }

  /** After a save: optimistic list update, toast, refresh detail. */
  onSaved(patient: ChallengePatient): void {
    const wasEdit = !!this.editing();
    this.drawerOpen.set(false);
    this.rows.update(rows => {
      const index = rows.findIndex(row => row.patient.id === patient.id);
      if (index >= 0) return rows.map((row, i) => i === index ? { ...row, patient } : row);
      return [{ patient, risk: null, lastVitalsAt: null }, ...rows];
    });
    this.snack.open(wasEdit ? 'Patient updated on the FHIR server' : 'Patient created on the FHIR server', 'OK', { duration: 2500 });
    this.detailRefresh.update(value => value + 1);
    this.select(patient.id);
  }

  toggleSortByRisk(): void { this.sortByRisk.update(value => !value); }
  toggleHighMedium(): void { this.highMediumOnly.update(value => !value); }

  /** Keyboard: / search · n new · ↑/↓ move · Enter open · Esc close drawer. */
  @HostListener('document:keydown', ['$event'])
  onKey(event: KeyboardEvent): void {
    if (event.key === 'Escape' && this.drawerOpen()) { this.closeDrawer(); return; }
    const target = event.target as HTMLElement | null;
    if (this.drawerOpen() || target?.closest('input, textarea, select, mat-select, [contenteditable]')) return;

    const rows = this.visibleRows();
    switch (event.key) {
      case '/': event.preventDefault(); this.searchBox?.nativeElement.focus(); break;
      case 'n': if (this.canWrite()) { event.preventDefault(); this.openNew(); } break;
      case 'ArrowDown': case 'ArrowUp':
        if (!rows.length) return;
        event.preventDefault();
        this.cursor.update(index => Math.max(0, Math.min(rows.length - 1, index + (event.key === 'ArrowDown' ? 1 : -1))));
        break;
      case 'Enter': { const row = rows[this.cursor()]; if (row) this.select(row.patient.id); break; }
    }
  }

  /** "Low-med · 3" style label for a row's risk badge. */
  riskLabel(row: ChallengePatientListItem): string {
    return row.risk ? `${row.risk.total} · ${this.bandLabel[row.risk.band]}` : 'No vitals';
  }

  private canWrite(): boolean {
    return this.writerRoles.some(role => this.auth.hasRole(role));
  }

  private describe(error: HttpErrorResponse): string {
    if (error.status === 503) return 'The FHIR challenge server is not configured or unavailable.';
    if (error.status === 504) return 'The FHIR server took too long to respond.';
    if (error.status === 0 || error.status >= 500) return 'Couldn\'t reach the FHIR server.';
    return 'Couldn\'t load patients.';
  }
}
