import { ChangeDetectionStrategy, Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatSelectModule } from '@angular/material/select';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatDialog, MatDialogModule } from '@angular/material/dialog';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { Observable, debounceTime, distinctUntilChanged, filter, switchMap } from 'rxjs';
import { AuthService } from '../../../core/services/auth.service';
import { AdminUser, UserService, UserStatusFilter } from '../../../core/services/user.service';
import { ConfirmDialogComponent, ConfirmDialogData } from '../../../shared/confirm-dialog/confirm-dialog.component';
import { UserFormDrawerComponent, UserFormDrawerData } from './user-form-drawer.component';
import { ResetPasswordDialogComponent } from './reset-password-dialog.component';
import { ROLES, apiErrorMessage, describeLastLogin, initialsOf, roleInfo } from './user-roles';

const DEFAULT_PAGE_SIZE = 20;
const SEARCH_DEBOUNCE_MS = 300;
const TOAST_MS = 3000;

// Admin screen: find, add, edit, lock/unlock, reset and deactivate users.
// All rules (unique usernames, last Admin, no self-deactivation) are enforced by the API;
// this screen mirrors them so people see why an action isn't available.
@Component({
  selector: 'app-user-management',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule, MatButtonModule, MatIconModule, MatMenuModule, MatSelectModule,
    MatButtonToggleModule, MatPaginatorModule, MatProgressBarModule, MatTooltipModule,
    MatDialogModule, MatSnackBarModule
  ],
  templateUrl: './user-management.component.html',
  styleUrls: ['./user-management.component.scss']
})
export class UserManagementComponent implements OnInit {
  private readonly userService = inject(UserService);
  private readonly auth = inject(AuthService);
  private readonly dialog = inject(MatDialog);
  private readonly snack = inject(MatSnackBar);
  private readonly destroyRef = inject(DestroyRef);

  readonly roles = ROLES;
  readonly roleInfo = roleInfo;
  readonly describeLastLogin = describeLastLogin;
  readonly initialsOf = initialsOf;
  private readonly myUsername = this.auth.getUsername();

  // ----- Filters and paging -----
  readonly searchControl = new FormControl('', { nonNullable: true });
  readonly roleControl = new FormControl('', { nonNullable: true });
  readonly statusControl = new FormControl<UserStatusFilter>('', { nonNullable: true });
  readonly page = signal(1);
  readonly pageSize = signal(DEFAULT_PAGE_SIZE);

  // ----- Data -----
  readonly users = signal<AdminUser[]>([]);
  readonly totalCount = signal(0);
  readonly loading = signal(false);
  readonly loadError = signal<string | null>(null);

  ngOnInit(): void {
    this.searchControl.valueChanges
      .pipe(debounceTime(SEARCH_DEBOUNCE_MS), distinctUntilChanged(), takeUntilDestroyed(this.destroyRef))
      .subscribe(() => this.reloadFromFirstPage());
    this.roleControl.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.reloadFromFirstPage());
    this.statusControl.valueChanges.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.reloadFromFirstPage());
    this.load();
  }

  // ----- Loading -----

  load(): void {
    this.loading.set(true);
    this.loadError.set(null);
    this.userService.list({
      search: this.searchControl.value,
      role: this.roleControl.value,
      status: this.statusControl.value,
      page: this.page(),
      pageSize: this.pageSize()
    }).subscribe({
      next: result => {
        this.users.set(result.items);
        this.totalCount.set(result.totalCount);
        this.loading.set(false);
      },
      error: error => {
        this.loading.set(false);
        this.loadError.set(apiErrorMessage(error, 'Users could not be loaded. Check your connection and try again.'));
      }
    });
  }

  onPage(event: PageEvent): void {
    this.page.set(event.pageIndex + 1);
    this.pageSize.set(event.pageSize);
    this.load();
  }

  clearFilters(): void {
    this.searchControl.setValue('', { emitEvent: false });
    this.roleControl.setValue('', { emitEvent: false });
    this.statusControl.setValue('', { emitEvent: false });
    this.reloadFromFirstPage();
  }

  get hasFilters(): boolean {
    return !!(this.searchControl.value || this.roleControl.value || this.statusControl.value);
  }

  isSelf(user: AdminUser): boolean {
    return user.username === this.myUsername;
  }

  // ----- Add and edit -----

  openAdd(): void {
    this.openDrawer({ user: null, isSelf: false }, 'User added.');
  }

  openEdit(user: AdminUser): void {
    this.openDrawer({ user, isSelf: this.isSelf(user) }, 'Changes saved.');
  }

  // ----- Row actions -----

  // Status text for a locked user: an admin lock has no end time; a timed lockout does
  describeLock(user: AdminUser): string {
    if (user.isLockedByAdmin || !user.lockoutEnd) return 'Locked by admin';
    const until = new Date(user.lockoutEnd).toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' });
    return `Locked until ${until}`;
  }

  // Hover text for the lock toggle; explains why it's disabled on your own row
  lockToggleLabel(user: AdminUser): string {
    if (this.isSelf(user)) return "You can't lock your own account";
    return user.isLockedOut ? 'Unlock account' : 'Lock account';
  }

  // Hover text for the active toggle; explains why it's disabled on your own row
  activeToggleLabel(user: AdminUser): string {
    if (this.isSelf(user)) return "You can't deactivate yourself";
    return user.isActive ? 'Deactivate' : 'Reactivate';
  }

  toggleLock(user: AdminUser): void {
    if (user.isLockedOut) this.unlock(user);
    else this.lock(user);
  }

  toggleActive(user: AdminUser): void {
    if (user.isActive) this.deactivate(user);
    else this.reactivate(user);
  }

  // Locks the account until an admin unlocks it. Unlike deactivating, the user still
  // shows as a current team member; they just can't sign in.
  lock(user: AdminUser): void {
    this.confirm({
      title: `Lock ${user.fullName}'s account?`,
      message: `${user.fullName} will be signed out and can't sign in until an administrator unlocks the account. Use this for a suspected compromised password or a temporary suspension.`,
      confirmLabel: 'Lock account',
      tone: 'danger'
    }).pipe(switchMap(() => this.userService.lock(user.id)))
      .subscribe({
        next: () => { this.toast(`${user.fullName} locked.`); this.load(); },
        error: error => this.toast(apiErrorMessage(error, 'The account could not be locked.'))
      });
  }

  unlock(user: AdminUser): void {
    this.runAction(this.userService.unlock(user.id), `${user.fullName} unlocked.`);
  }

  resetPassword(user: AdminUser): void {
    this.dialog.open(ResetPasswordDialogComponent, { data: { fullName: user.fullName }, width: '440px' })
      .afterClosed()
      .pipe(filter((password): password is string => !!password), switchMap(password => this.userService.resetPassword(user.id, password)))
      .subscribe({
        next: () => this.toast(`Password reset for ${user.fullName}.`),
        error: error => this.toast(apiErrorMessage(error, 'The password could not be reset.'))
      });
  }

  deactivate(user: AdminUser): void {
    this.confirm({
      title: `Deactivate ${user.fullName}?`,
      message: `${user.fullName} will be signed out and won't be able to sign in. Their notes and history stay. You can reactivate them later.`,
      confirmLabel: 'Deactivate',
      tone: 'danger'
    }).pipe(switchMap(() => this.userService.setActive(user.id, false)))
      .subscribe({
        next: () => { this.toast(`${user.fullName} deactivated.`); this.load(); },
        error: error => this.toast(apiErrorMessage(error, 'The user could not be deactivated.'))
      });
  }

  reactivate(user: AdminUser): void {
    this.runAction(this.userService.setActive(user.id, true), `${user.fullName} reactivated.`);
  }

  // ----- Helpers -----

  private reloadFromFirstPage(): void {
    this.page.set(1);
    this.load();
  }

  // Opens the add/edit drawer on the right and reloads after a save
  private openDrawer(data: UserFormDrawerData, savedMessage: string): void {
    this.dialog.open<UserFormDrawerComponent, UserFormDrawerData, AdminUser>(UserFormDrawerComponent, {
      data,
      panelClass: 'drawer-panel',
      position: { right: '0', top: '0' },
      height: '100vh',
      width: '480px',
      maxWidth: '100vw',
      autoFocus: 'first-tabbable'
    }).afterClosed().subscribe(saved => {
      if (!saved) return;
      this.toast(savedMessage);
      this.load();
    });
  }

  // Emits once when the person confirms; completes silently when they cancel
  private confirm(data: ConfirmDialogData): Observable<boolean> {
    return this.dialog.open(ConfirmDialogComponent, { data, width: '440px' })
      .afterClosed()
      .pipe(filter((confirmed): confirmed is boolean => confirmed === true));
  }

  // Runs a simple API action, then shows a message and reloads the list
  private runAction(action: Observable<unknown>, successMessage: string): void {
    action.subscribe({
      next: () => { this.toast(successMessage); this.load(); },
      error: error => this.toast(apiErrorMessage(error, 'That didn\'t work. Try again.'))
    });
  }

  private toast(message: string): void {
    this.snack.open(message, undefined, { duration: TOAST_MS });
  }
}
