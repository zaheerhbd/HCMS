import { Component, HostListener, OnInit, ElementRef, ViewChild, inject, signal, computed } from '@angular/core';
import { NavigationEnd, Router, RouterOutlet, RouterLink, RouterLinkActive } from '@angular/router';
import { BreakpointObserver } from '@angular/cdk/layout';
import { toSignal } from '@angular/core/rxjs-interop';
import { filter, map } from 'rxjs';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { AuthService } from '../../core/services/auth.service';
import { ThemeService } from '../../core/services/theme.service';
import { NotificationService } from '../../core/services/notification.service';
import { NotificationBellComponent } from '../../core/components/notification-bell/notification-bell.component';
import { TaskService } from '../../features/tasks/task.service';
import { TaskDto } from '../../core/models/case.models';

interface NavItem {
  label: string;
  icon: string;
  route: string;
  roles?: string[];
}

interface NavGroup {
  label: string;
  items: NavItem[];
}

// Screen width below which the sidebar becomes a slide-over menu
const COMPACT_LAYOUT_QUERY = '(max-width: 959px)';

@Component({
  selector: 'app-shell',
  standalone: true,
  imports: [
    RouterOutlet,
    RouterLink,
    RouterLinkActive,
    MatSidenavModule,
    MatIconModule,
    MatButtonModule,
    MatTooltipModule,
    NotificationBellComponent
  ],
  templateUrl: './app-shell.component.html',
  styleUrls: ['./app-shell.component.scss']
})
export class AppShellComponent implements OnInit {
  readonly auth = inject(AuthService);
  readonly theme = inject(ThemeService);
  private readonly router = inject(Router);
  private readonly taskSvc = inject(TaskService);
  private readonly notificationSvc = inject(NotificationService);

  @ViewChild('searchInput') private searchInput?: ElementRef<HTMLInputElement>;

  readonly overdueTaskCount = signal(0);

  // ----- Navigation (grouped like signs in a hospital corridor) -----
  private readonly navGroups: NavGroup[] = [
    {
      label: 'Daily work',
      items: [
        { label: 'Dashboard', icon: 'space_dashboard', route: '/dashboard' },
        { label: 'Patients', icon: 'people_outline', route: '/patients' },
        { label: 'Cases', icon: 'folder_open', route: '/cases' },
        { label: 'Tasks', icon: 'task_alt', route: '/tasks' },
        { label: 'Appointments', icon: 'event', route: '/appointments' }
      ]
    },
    {
      label: 'Records and data',
      items: [
        { label: 'Reports', icon: 'insert_chart_outlined', route: '/reports' },
        { label: 'FHIR tools', icon: 'hub', route: '/fhir' },
        { label: 'FHIR Connect', icon: 'monitor_heart', route: '/fhir-connect' }
      ]
    },
    {
      label: 'Administration',
      items: [
        { label: 'Users and roles', icon: 'manage_accounts', route: '/admin/users', roles: ['Admin'] },
        { label: 'Audit log', icon: 'history', route: '/admin/audit', roles: ['Admin'] }
      ]
    }
  ];

  // Groups with only the items the signed-in user may see; empty groups are dropped
  readonly visibleGroups: NavGroup[] = this.navGroups
    .map(group => ({
      ...group,
      items: group.items.filter(item => !item.roles || item.roles.some(role => this.auth.hasRole(role)))
    }))
    .filter(group => group.items.length > 0);

  // ----- Layout -----
  readonly isCompact = toSignal(
    inject(BreakpointObserver).observe(COMPACT_LAYOUT_QUERY).pipe(map(state => state.matches)),
    { initialValue: false }
  );
  readonly navOpen = signal(false);

  // Current URL, used for the breadcrumb in the top bar
  private readonly currentUrl = toSignal(
    this.router.events.pipe(
      filter((event): event is NavigationEnd => event instanceof NavigationEnd),
      map(event => event.urlAfterRedirects)
    ),
    { initialValue: this.router.url }
  );

  // Breadcrumb: "<group> › <page>" for the nav item that matches the URL
  readonly breadcrumb = computed(() => {
    const path = (this.currentUrl() ?? '').split('?')[0];
    for (const group of this.visibleGroups) {
      const match = group.items.find(item => path === item.route || path.startsWith(item.route + '/'));
      if (match) return { group: group.label === 'Administration' ? group.label : null, page: match.label };
    }
    return { group: null, page: '' };
  });

  // ----- Signed-in user -----
  readonly username = this.auth.getUsername() ?? '';
  readonly primaryRole = this.formatRole(this.auth.getRoles()[0] ?? '');
  readonly initials = this.username.slice(0, 2).toUpperCase();

  ngOnInit(): void {
    this.notificationSvc.startPolling();
    this.loadOverdueTaskCount();

    // Close the slide-over menu after navigating on small screens
    this.router.events
      .pipe(filter(event => event instanceof NavigationEnd))
      .subscribe(() => this.navOpen.set(false));
  }

  // Sends the search text to the patient list, which filters by name or MRN
  search(text: string): void {
    const query = text.trim();
    if (!query) return;
    this.router.navigate(['/patients'], { queryParams: { q: query } });
    this.searchInput?.nativeElement.blur();
  }

  // Ctrl+K (or Cmd+K) focuses the global search box
  @HostListener('document:keydown', ['$event'])
  onKeydown(event: KeyboardEvent): void {
    if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
      event.preventDefault();
      this.searchInput?.nativeElement.focus();
    }
  }

  // Counts the user's tasks that are past due and not finished, for the sidebar badge
  private loadOverdueTaskCount(): void {
    this.taskSvc.getMyTasks().subscribe({
      next: (tasks: TaskDto[]) => {
        const now = new Date();
        this.overdueTaskCount.set(tasks.filter(task =>
          task.dueDate &&
          task.status !== 'Done' &&
          task.status !== 'Cancelled' &&
          new Date(task.dueDate) < now
        ).length);
      },
      error: () => {}
    });
  }

  // "CareCoordinator" → "Care coordinator", "ReadOnly" → "Read only"
  private formatRole(role: string): string {
    const words = role.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase();
    return words.charAt(0).toUpperCase() + words.slice(1);
  }
}
