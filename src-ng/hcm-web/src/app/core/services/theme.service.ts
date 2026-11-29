import { Injectable, signal } from '@angular/core';

export type ThemeMode = 'light' | 'dark';

// Holds the light/dark choice. The value lives on <html data-theme="…">, which the
// global stylesheet reads, and is saved per browser in localStorage.
// index.html applies the saved value before Angular starts, so there is no flash.
@Injectable({ providedIn: 'root' })
export class ThemeService {
  private static readonly STORAGE_KEY = 'hcms-theme';

  readonly mode = signal<ThemeMode>(this.readInitialMode());

  // Switches between light and dark and remembers the choice
  toggle(): void {
    this.set(this.mode() === 'dark' ? 'light' : 'dark');
  }

  // Applies a specific mode and remembers it
  set(mode: ThemeMode): void {
    this.mode.set(mode);
    document.documentElement.setAttribute('data-theme', mode);
    localStorage.setItem(ThemeService.STORAGE_KEY, mode);
  }

  // Uses the attribute set by index.html; light is the default until the user picks dark
  private readInitialMode(): ThemeMode {
    return document.documentElement.getAttribute('data-theme') === 'dark' ? 'dark' : 'light';
  }
}
