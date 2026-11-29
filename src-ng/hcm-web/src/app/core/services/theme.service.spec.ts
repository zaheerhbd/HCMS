import { TestBed } from '@angular/core/testing';
import { ThemeService } from './theme.service';

describe('ThemeService', () => {
  beforeEach(() => {
    document.documentElement.setAttribute('data-theme', 'light');
    localStorage.removeItem('hcms-theme');
    TestBed.configureTestingModule({});
  });

  afterEach(() => {
    document.documentElement.setAttribute('data-theme', 'light');
    localStorage.removeItem('hcms-theme');
  });

  it('starts from the attribute that index.html applied', () => {
    expect(TestBed.inject(ThemeService).mode()).toBe('light');
  });

  it('toggle switches mode, updates <html> and remembers the choice', () => {
    const service = TestBed.inject(ThemeService);

    service.toggle();

    expect(service.mode()).toBe('dark');
    expect(document.documentElement.getAttribute('data-theme')).toBe('dark');
    expect(localStorage.getItem('hcms-theme')).toBe('dark');
  });
});
