import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { UserManagementComponent } from './user-management.component';
import { AuthService } from '../../../core/services/auth.service';
import { AdminUser } from '../../../core/services/user.service';
import { environment } from '../../../../environments/environment';

function user(overrides: Partial<AdminUser>): AdminUser {
  return {
    id: crypto.randomUUID(), username: 'jdoe', email: 'jdoe@hcms.local', firstName: 'Jane', lastName: 'Doe',
    fullName: 'Jane Doe', isActive: true, isLockedOut: false, isLockedByAdmin: false, lockoutEnd: null, lastLoginAt: null,
    roles: ['Clinician'], createdAt: '2026-11-01T00:00:00Z', ...overrides
  };
}

describe('UserManagementComponent', () => {
  let fixture: ComponentFixture<UserManagementComponent>;
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [UserManagementComponent],
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideNoopAnimations(),
        { provide: AuthService, useValue: { getUsername: () => 'admin', hasRole: () => true, getRoles: () => ['Admin'] } }
      ]
    }).compileComponents();

    fixture = TestBed.createComponent(UserManagementComponent);
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  // Answers the initial list request with the given users
  function flushList(items: AdminUser[]): void {
    const request = http.expectOne(r => r.url === `${environment.apiUrl}/users`);
    expect(request.request.params.get('page')).toBe('1');
    request.flush({ totalCount: items.length, page: 1, pageSize: 20, items });
    fixture.detectChanges();
  }

  it('lists users with role labels, status and a "You" marker on your own row', () => {
    flushList([
      user({ username: 'admin', fullName: 'System Administrator', roles: ['Admin'] }),
      user({ username: 'mbell', fullName: 'Marcus Bell', isLockedOut: true, isLockedByAdmin: true }),
      user({ username: 'kasante', fullName: 'Kwame Asante', isActive: false, roles: ['ReadOnly'] })
    ]);

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('3 users');
    expect(text).toContain('You');
    expect(text).toContain('Locked by admin');
    expect(text).toContain('Deactivated');
    expect(text).toContain('Read only');
    expect(text).toContain('Never');
  });

  it('shows lock and active toggles, disabled on your own row', () => {
    flushList([
      user({ id: 'u1', username: 'admin', fullName: 'System Administrator', roles: ['Admin'] }),
      user({ id: 'u2', username: 'mbell', fullName: 'Marcus Bell', isLockedOut: true, isLockedByAdmin: true })
    ]);

    const root = fixture.nativeElement as HTMLElement;
    const lockToggles = root.querySelectorAll<HTMLButtonElement>('button.lock-toggle');
    expect(lockToggles.length).toBe(2);
    expect(lockToggles[0].disabled).toBeTrue();                         // own row
    expect(lockToggles[1].getAttribute('aria-label')).toContain('Unlock account');
    expect(lockToggles[1].getAttribute('aria-pressed')).toBe('true');

    const component = fixture.componentInstance;
    expect(component.activeToggleLabel(user({ username: 'admin' }))).toBe("You can't deactivate yourself");
    expect(component.activeToggleLabel(user({ username: 'x', isActive: false }))).toBe('Reactivate');
    expect(component.describeLock(user({ isLockedOut: true, isLockedByAdmin: false, lockoutEnd: '2026-11-30T10:05:00Z' }))).toMatch(/^Locked until /);
  });

  it('sends the status filter to the API', () => {
    flushList([]);

    fixture.componentInstance.statusControl.setValue('locked');

    const request = http.expectOne(r => r.url === `${environment.apiUrl}/users`);
    expect(request.request.params.get('status')).toBe('locked');
    request.flush({ totalCount: 0, page: 1, pageSize: 20, items: [] });
  });

  it('shows a clear-filters prompt when filters match nobody', () => {
    flushList([]);
    fixture.componentInstance.roleControl.setValue('Supervisor');
    http.expectOne(r => r.url === `${environment.apiUrl}/users`).flush({ totalCount: 0, page: 1, pageSize: 20, items: [] });
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).textContent).toContain('No users match these filters.');
  });
});
