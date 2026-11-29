import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { AbstractControl, FormBuilder, FormGroup, ReactiveFormsModule, ValidationErrors, Validators } from '@angular/forms';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatIconModule } from '@angular/material/icon';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatCheckboxModule } from '@angular/material/checkbox';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Observable, of, switchMap } from 'rxjs';
import { AdminUser, UserService } from '../../../core/services/user.service';
import { MIN_PASSWORD_LENGTH, ROLES, apiErrorMessage } from './user-roles';

export interface UserFormDrawerData {
  user: AdminUser | null;   // null = add a new user
  isSelf: boolean;          // editing your own account
}

const MAX_NAME_LENGTH = 100;

// Requires at least one ticked role in the roles group
function atLeastOneRole(group: AbstractControl): ValidationErrors | null {
  // getRawValue includes disabled controls (e.g. your own locked Admin role)
  const values = Object.values((group as FormGroup).getRawValue() as Record<string, boolean>);
  return values.some(Boolean) ? null : { noRole: true };
}

// Slide-in panel to add a user or edit one. Opened with MatDialog (panelClass "drawer-panel").
// Closes with the saved user, or undefined when cancelled.
@Component({
  selector: 'app-user-form-drawer',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [MatTooltipModule,
    ReactiveFormsModule, MatDialogModule, MatButtonModule, MatIconModule,
    MatFormFieldModule, MatInputModule, MatCheckboxModule, MatProgressSpinnerModule
  ],
  templateUrl: './user-form-drawer.component.html',
  styleUrls: ['./user-form-drawer.component.scss']
})
export class UserFormDrawerComponent {
  readonly data = inject<UserFormDrawerData>(MAT_DIALOG_DATA);
  private readonly dialogRef = inject(MatDialogRef<UserFormDrawerComponent, AdminUser>);
  private readonly users = inject(UserService);
  private readonly fb = inject(FormBuilder);

  readonly roles = ROLES;
  readonly isEdit = this.data.user !== null;
  readonly minPasswordLength = MIN_PASSWORD_LENGTH;
  readonly saving = signal(false);
  readonly serverError = signal<string | null>(null);

  readonly form = this.fb.nonNullable.group({
    firstName: [this.data.user?.firstName ?? '', [Validators.required, Validators.maxLength(MAX_NAME_LENGTH)]],
    lastName: [this.data.user?.lastName ?? '', [Validators.required, Validators.maxLength(MAX_NAME_LENGTH)]],
    username: [{ value: this.data.user?.username ?? '', disabled: this.isEdit }, [Validators.required, Validators.maxLength(MAX_NAME_LENGTH)]],
    email: [this.data.user?.email ?? '', [Validators.required, Validators.email]],
    password: ['', this.isEdit ? [] : [Validators.required, Validators.minLength(MIN_PASSWORD_LENGTH)]],
    roles: this.fb.nonNullable.group(
      Object.fromEntries(ROLES.map(role => [role.name, this.initialRoleValue(role.name)])),
      { validators: atLeastOneRole }
    )
  });

  constructor() {
    // Admins can't take away their own Admin role (the API enforces this too)
    if (this.data.isSelf) this.form.controls.roles.get('Admin')?.disable();
  }

  // True for the role checkbox that is locked on your own account
  isRoleLocked(roleName: string): boolean {
    return this.data.isSelf && roleName === 'Admin';
  }

  // Validates, then creates the user or saves details and (if changed) roles
  save(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    this.saving.set(true);
    this.serverError.set(null);

    const value = this.form.getRawValue();
    const selectedRoles = ROLES.filter(role => value.roles[role.name] || this.isRoleLocked(role.name)).map(role => role.name);

    this.saveRequest(value, selectedRoles).subscribe({
      next: user => this.dialogRef.close(user),
      error: error => {
        this.saving.set(false);
        this.serverError.set(apiErrorMessage(error, 'The user could not be saved. Check the details and try again.'));
      }
    });
  }

  cancel(): void {
    this.dialogRef.close();
  }

  // Builds the API call(s): create for a new user, update + optional role change for an edit
  private saveRequest(value: ReturnType<typeof this.form.getRawValue>, roles: string[]): Observable<AdminUser> {
    const details = { firstName: value.firstName.trim(), lastName: value.lastName.trim(), email: value.email.trim() };

    if (!this.data.user) {
      return this.users.create({ ...details, username: value.username.trim(), password: value.password, roles });
    }

    const userId = this.data.user.id;
    const rolesChanged = [...roles].sort().join() !== [...this.data.user.roles].sort().join();
    return this.users.update(userId, details).pipe(
      switchMap(updated => rolesChanged ? this.users.setRoles(userId, roles) : of(updated))
    );
  }

  // New users start as care coordinators; existing users keep their roles
  private initialRoleValue(roleName: string): boolean {
    return this.data.user ? this.data.user.roles.includes(roleName) : roleName === 'CareCoordinator';
  }
}
