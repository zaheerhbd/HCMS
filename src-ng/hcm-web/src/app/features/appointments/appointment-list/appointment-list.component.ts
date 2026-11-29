import { Component, OnInit } from '@angular/core';
import { CommonModule } from '@angular/common';
import { RouterLink, Router } from '@angular/router';
import { ReactiveFormsModule, FormControl } from '@angular/forms';
import { MatTableModule } from '@angular/material/table';
import { MatButtonModule } from '@angular/material/button';
import { MatTooltipModule } from '@angular/material/tooltip';
import { MatIconModule } from '@angular/material/icon';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatSelectModule } from '@angular/material/select';
import { MatPaginatorModule, PageEvent } from '@angular/material/paginator';
import { MatChipsModule } from '@angular/material/chips';
import { MatSnackBar, MatSnackBarModule } from '@angular/material/snack-bar';
import { debounceTime, distinctUntilChanged } from 'rxjs/operators';
import { AppointmentService } from '../appointment.service';
import { AppointmentDto } from '../../../core/models/appointment.models';
import { AuthService } from '../../../core/services/auth.service';

// Colour map for status text. Backgrounds are generated in statusBg()
const STATUS_COLORS: Record<string, string> = {
  Scheduled: 'var(--hc-teal)',
  Confirmed: 'var(--hc-ok)',
  Completed: 'var(--hc-violet)',
  NoShow: 'var(--hc-risk)',
  Cancelled: 'var(--hc-ink-3)'
};

@Component({
  selector: 'app-appointment-list',
  standalone: true,
  imports: [MatTooltipModule,
    CommonModule,
    RouterLink,
    ReactiveFormsModule,
    MatTableModule,
    MatButtonModule,
    MatIconModule,
    MatFormFieldModule,
    MatSelectModule,
    MatPaginatorModule,
    MatChipsModule,
    MatSnackBarModule
  ],
  templateUrl: './appointment-list.component.html',
  styleUrls: ['./appointment-list.component.scss']
})
export class AppointmentListComponent implements OnInit {
  appointments: AppointmentDto[] = [];
  totalCount = 0;
  page = 1;
  pageSize = 20;
  loading = false;
  statuses = ['Scheduled', 'Confirmed', 'Completed', 'NoShow', 'Cancelled'];
  columns = ['patient', 'provider', 'type', 'scheduledStart', 'status', 'actions'];
  statusFilter = new FormControl('');

  get canSchedule(): boolean {
    return this.auth.hasRole('Admin') || this.auth.hasRole('CareCoordinator') || this.auth.hasRole('Supervisor');
  }

  constructor(
    public router: Router,
    private svc: AppointmentService,
    private auth: AuthService,
    private snack: MatSnackBar
  ) {}

  ngOnInit(): void {
    this.load();
    this.statusFilter.valueChanges
      .pipe(debounceTime(300), distinctUntilChanged())
      .subscribe(() => { this.page = 1; this.load(); });
  }

  load(): void {
    this.loading = true;
    this.svc.list(this.page, this.pageSize, this.statusFilter.value || undefined).subscribe({
      next: res => {
        this.appointments = res.items;
        this.totalCount = res.totalCount;
        this.loading = false;
      },
      error: () => {
        this.snack.open('Failed to load appointments.', 'Close', { duration: 3000 });
        this.loading = false;
      }
    });
  }

  onPage(e: PageEvent): void {
    this.page = e.pageIndex + 1;
    this.pageSize = e.pageSize;
    this.load();
  }

  // Light background tint paired with the STATUS_COLORS text colour
  statusBg(status: string): string {
    const map: Record<string, string> = {
      Scheduled: 'var(--hc-teal-soft)',
      Confirmed: 'var(--hc-ok-soft)',
      Completed: 'var(--hc-violet-soft)',
      NoShow: 'var(--hc-warn-soft)',
      Cancelled: 'var(--hc-muted-soft)'
    };
    return map[status] ?? 'var(--hc-muted-soft)';
  }

  statusColor(status: string): string {
    return STATUS_COLORS[status] ?? 'var(--hc-ink-3)';
  }
}
