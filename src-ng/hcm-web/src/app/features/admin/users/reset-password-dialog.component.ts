import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { FormControl, ReactiveFormsModule, Validators } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MIN_PASSWORD_LENGTH } from './user-roles';

// Asks for a new temporary password. Closes with the password, or undefined when cancelled.
// The component never stores or logs the value.
@Component({
  selector: 'app-reset-password-dialog',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, MatDialogModule, MatButtonModule, MatFormFieldModule, MatInputModule],
  template: `
    <h2 mat-dialog-title>Reset password for {{ data.fullName }}?</h2>
    <mat-dialog-content>
      <p class="lead">They'll be signed out everywhere and will need this temporary password to sign in.</p>
      <mat-form-field appearance="outline" class="full">
        <mat-label>New temporary password</mat-label>
        <input matInput [formControl]="password" autocomplete="new-password" cdkFocusInitial (keydown.enter)="confirm()">
        <mat-error>Use at least {{ minLength }} characters.</mat-error>
      </mat-form-field>
    </mat-dialog-content>
    <mat-dialog-actions align="end">
      <button mat-stroked-button mat-dialog-close>Cancel</button>
      <button mat-flat-button (click)="confirm()">Reset password</button>
    </mat-dialog-actions>
  `,
  styles: [`.lead { margin: 0 0 16px; color: var(--hc-ink-2); } .full { width: 100%; }`]
})
export class ResetPasswordDialogComponent {
  readonly data = inject<{ fullName: string }>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(MatDialogRef<ResetPasswordDialogComponent, string>);

  readonly minLength = MIN_PASSWORD_LENGTH;
  readonly password = new FormControl('', { nonNullable: true, validators: [Validators.required, Validators.minLength(MIN_PASSWORD_LENGTH)] });

  confirm(): void {
    if (this.password.invalid) {
      this.password.markAsTouched();
      return;
    }
    this.dialogRef.close(this.password.value);
  }
}
