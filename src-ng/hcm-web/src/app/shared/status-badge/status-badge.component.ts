import { ChangeDetectionStrategy, Component, Input } from '@angular/core';

// Case status shown as a soft-coloured chip (global .chip styles).
// Colours carry meaning: teal open, green in progress, amber on hold, grey closed, violet reopened.
const STATUS_CHIP_CLASS: Record<string, string> = {
  open: 'teal',
  inprogress: 'ok',
  onhold: 'warn',
  closed: '',
  reopened: 'violet',
  escalated: 'crit'
};

@Component({
  selector: 'app-status-badge',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<span [class]="'chip ' + chipClass">{{ label }}</span>`
})
export class StatusBadgeComponent {
  @Input() status = '';

  get chipClass(): string {
    return STATUS_CHIP_CLASS[this.status?.toLowerCase()] ?? '';
  }

  // "InProgress" → "In progress", "OnHold" → "On hold"
  get label(): string {
    const words = (this.status ?? '').replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase();
    return words.charAt(0).toUpperCase() + words.slice(1);
  }
}
