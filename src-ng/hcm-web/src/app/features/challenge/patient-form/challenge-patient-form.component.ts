import { ChangeDetectionStrategy, Component, ElementRef, OnChanges, ViewChild, inject, input, output, signal } from '@angular/core';
import { FormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { HttpErrorResponse } from '@angular/common/http';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatSelectModule } from '@angular/material/select';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatIconModule } from '@angular/material/icon';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { ChallengeService } from '../../../core/services/challenge.service';
import { ChallengePatient, ChallengeProblem, FHIR_GENDERS, FhirGender, SaveChallengePatient } from '../../../core/models/challenge.models';
import {
  MAX_NAME_LENGTH, EARLIEST_BIRTH_DATE, birthDateValidator, fhirGenderValidator, givenNamesValidator, splitGivenNames, todayIso
} from '../challenge-validators';

/**
 * Create / edit form shown in the side drawer. Validation mirrors the server; server
 * 400 errors are mapped onto the matching field, and a 409 shows a reload banner.
 */
@Component({
  selector: 'app-challenge-patient-form',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatTooltipModule, ReactiveFormsModule, MatFormFieldModule, MatInputModule, MatSelectModule, MatButtonModule, MatIconModule, MatProgressSpinnerModule],
  templateUrl: './challenge-patient-form.component.html',
  styleUrl: './challenge-patient-form.component.scss'
})
export class ChallengePatientFormComponent implements OnChanges {
  private readonly fb = inject(FormBuilder);
  private readonly api = inject(ChallengeService);

  /** Patient to edit, or null to create. */
  readonly patient = input<ChallengePatient | null>(null);
  readonly saved = output<ChallengePatient>();
  readonly cancelled = output<void>();

  @ViewChild('firstField') firstField?: ElementRef<HTMLInputElement>;

  readonly genders = FHIR_GENDERS;
  readonly maxDate = todayIso();
  readonly minDate = EARLIEST_BIRTH_DATE;
  readonly maxLength = MAX_NAME_LENGTH;

  readonly saving = signal(false);
  readonly conflict = signal(false);
  readonly formError = signal<string | null>(null);
  readonly version = signal<string | null>(null);

  readonly form = this.fb.nonNullable.group({
    givenNames: ['', [givenNamesValidator, Validators.maxLength(MAX_NAME_LENGTH)]],
    family: ['', [Validators.required, Validators.maxLength(MAX_NAME_LENGTH)]],
    gender: ['' as FhirGender | '', [Validators.required, fhirGenderValidator]],
    birthDate: ['', [Validators.required, birthDateValidator()]]
  });

  /** Resets the form whenever a different patient (or "new") is opened. */
  ngOnChanges(): void {
    this.fill(this.patient());
    setTimeout(() => this.firstField?.nativeElement.focus(), 150);
  }

  /** Validates, then creates or updates; maps 400/409 responses into the UI. */
  submit(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.saving()) return;

    const value = this.form.getRawValue();
    const body: SaveChallengePatient = {
      givenNames: splitGivenNames(value.givenNames),
      family: value.family.trim(),
      gender: value.gender as FhirGender,
      birthDate: value.birthDate
    };
    const current = this.patient();
    const request$ = current ? this.api.update(current.id, this.version() ?? current.version, body) : this.api.create(body);

    this.saving.set(true);
    this.formError.set(null);
    request$.subscribe({
      next: patient => { this.saving.set(false); this.saved.emit(patient); },
      error: (error: HttpErrorResponse) => { this.saving.set(false); this.handleError(error); }
    });
  }

  /** Re-reads the latest version after a conflict, keeping the user's edits visible. */
  reloadLatest(): void {
    const current = this.patient();
    if (!current) return;
    this.api.get(current.id).subscribe(latest => {
      this.fill(latest);
      this.conflict.set(false);
    });
  }

  /** Message for a field's first error (template helper). */
  errorFor(field: keyof typeof this.form.controls): string {
    const errors = this.form.controls[field].errors ?? {};
    if (errors['server']) return errors['server'];
    if (errors['required']) return field === 'givenNames' ? 'At least one given name is required.' : 'This field is required.';
    if (errors['maxlength']) return `Max ${MAX_NAME_LENGTH} characters.`;
    if (errors['fhirGender']) return 'Choose male, female, other or unknown.';
    if (errors['futureDate']) return 'Date of birth cannot be in the future.';
    if (errors['tooOld']) return 'Date of birth cannot be before 1900.';
    if (errors['dateFormat']) return 'Enter a valid date.';
    return '';
  }

  // Loads a patient (or blanks) into the form
  private fill(patient: ChallengePatient | null): void {
    this.conflict.set(false);
    this.formError.set(null);
    this.version.set(patient?.version ?? null);
    this.form.reset({
      givenNames: patient?.givenNames.join(' ') ?? '',
      family: patient?.family ?? '',
      gender: patient?.gender ?? '',
      birthDate: patient?.birthDate ?? ''
    });
  }

  // 409 → conflict banner; 400 → per-field errors; other → generic message
  private handleError(error: HttpErrorResponse): void {
    if (error.status === 409) { this.conflict.set(true); return; }

    const problem = (error.error ?? {}) as ChallengeProblem;
    if (error.status === 400 && problem.errors) {
      let mapped = false;
      for (const [field, messages] of Object.entries(problem.errors)) {
        const control = this.form.get(field);
        if (control) { control.setErrors({ server: messages[0] }); control.markAsTouched(); mapped = true; }
      }
      if (mapped) return;
    }
    this.formError.set(problem.Detail ?? problem.detail ?? 'Saving failed. Please try again.');
  }
}
