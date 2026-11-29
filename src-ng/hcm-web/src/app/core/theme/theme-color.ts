import { Chart } from 'chart.js';

// Canvas charts can't read CSS variables, and our tokens use light-dark(), so
// getPropertyValue would return the raw "light-dark(…)" text. Instead we let the
// browser resolve the token on a hidden element and read back the computed rgb().
export function themeColor(token: string): string {
  const probe = document.createElement('span');
  probe.style.color = `var(${token})`;
  probe.style.display = 'none';
  document.body.appendChild(probe);
  const resolved = getComputedStyle(probe).color;
  probe.remove();
  return resolved || '#768689';
}

// Series colours for charts with several categories, in a fixed order
export function chartSeriesColors(): string[] {
  return ['--hc-teal', '--hc-ok', '--hc-risk', '--hc-violet', '--hc-crit', '--hc-warn', '--hc-ink-3'].map(themeColor);
}

// Sets Chart.js fonts, text and grid colours to match the current theme.
// Call before creating charts.
export function applyChartTheme(): void {
  Chart.defaults.font.family = "'IBM Plex Sans', 'Segoe UI', system-ui, sans-serif";
  Chart.defaults.color = themeColor('--hc-ink-2');
  Chart.defaults.borderColor = themeColor('--hc-line');
}
