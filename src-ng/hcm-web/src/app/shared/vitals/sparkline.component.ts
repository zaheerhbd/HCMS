import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';

/** Tiny inline-SVG trend line (no chart library) for the vital-sign tiles. */
@Component({
  selector: 'app-sparkline',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    @if (points()) {
      <svg viewBox="0 0 100 24" preserveAspectRatio="none" role="img" [attr.aria-label]="label()">
        <polyline [attr.points]="points()" fill="none" stroke="currentColor" stroke-width="1.8" vector-effect="non-scaling-stroke" />
      </svg>
    } @else {
      <span class="flat">no trend</span>
    }
  `,
  styles: [`
    :host { display: block; height: 24px; }
    svg { width: 100%; height: 24px; display: block; }
    .flat { font-size: 11px; opacity: .6; }
  `]
})
export class SparklineComponent {
  /** Values oldest → newest. */
  readonly values = input<number[]>([]);
  readonly label = input('trend');

  // Maps values into a 100×24 box; needs at least two points
  readonly points = computed(() => {
    const values = this.values();
    if (values.length < 2) return null;
    const min = Math.min(...values);
    const span = Math.max(...values) - min || 1;
    return values
      .map((value, index) => `${(index / (values.length - 1) * 100).toFixed(1)},${(22 - (value - min) / span * 20).toFixed(1)}`)
      .join(' ');
  });
}
