import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { provideNoopAnimations } from '@angular/platform-browser/animations';
import { CaseVitalsComponent } from './case-vitals.component';
import { CaseVitals, VitalTrend } from '../../../core/models/challenge.models';
import { environment } from '../../../../environments/environment';

const CASE_NUMBER = 'CASE-2026-00001';
const EARLIER = '2026-11-30T08:00:00+00:00';
const LATER = '2026-11-30T10:00:00+00:00';

// Two readings of one vital: earlier → later
function trend(earlier: number, later: number, unit: string): VitalTrend {
  return {
    latest: { value: later, unit, effectiveAt: LATER },
    series: [{ value: earlier, unit, effectiveAt: EARLIER }, { value: later, unit, effectiveAt: LATER }]
  };
}

const WITH_READINGS: CaseVitals = {
  vitals: {
    systolic: trend(120, 98, 'mmHg'), diastolic: trend(78, 60, 'mmHg'), heartRate: trend(80, 118, '/min'),
    respiratoryRate: trend(16, 26, '/min'), temperature: trend(36.8, 38.8, '°C'), spO2: trend(97, 92, '%')
  },
  news2: {
    total: 10, band: 'High', missing: [], isPartial: false, basedOn: LATER, isStale: false,
    parameters: [
      { parameter: 'RespiratoryRate', value: 26, points: 3 }, { parameter: 'SpO2', value: 92, points: 2 },
      { parameter: 'SystolicBp', value: 98, points: 2 }, { parameter: 'HeartRate', value: 118, points: 2 },
      { parameter: 'Temperature', value: 38.8, points: 1 }
    ]
  },
  lastVitalsAt: LATER,
  readingCount: 12,
  sources: ['EHR Connect']
};

describe('CaseVitalsComponent', () => {
  let fixture: ComponentFixture<CaseVitalsComponent>;
  let http: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [CaseVitalsComponent],
      providers: [provideHttpClient(), provideHttpClientTesting(), provideNoopAnimations()]
    }).compileComponents();

    fixture = TestBed.createComponent(CaseVitalsComponent);
    fixture.componentRef.setInput('caseNumber', CASE_NUMBER);
    http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
  });

  afterEach(() => http.verify());

  function respond(body: CaseVitals): HTMLElement {
    http.expectOne(`${environment.apiUrl}/cases/${CASE_NUMBER}/vitals`).flush(body);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('shows tiles, the NEWS2 band, the source and one table row per measurement time', () => {
    const root = respond(WITH_READINGS);

    expect(root.querySelectorAll('.tile').length).toBe(5);
    expect(root.querySelector('.tile')?.textContent).toContain('98/60');
    expect(root.querySelector('.score')?.textContent).toContain('10');
    expect(root.querySelector('.score')?.classList).toContain('band-High');
    expect(root.textContent).toContain('Copied from EHR Connect');

    const rows = root.querySelectorAll('table.readings tbody tr');
    expect(rows.length).toBe(2);
    expect(rows[0].textContent).toContain('118');   // newest first
  });

  it('explains where vitals come from when the case has none', () => {
    const empty: CaseVitals = {
      ...WITH_READINGS,
      vitals: Object.fromEntries(Object.keys(WITH_READINGS.vitals).map(k => [k, { latest: null, series: [] }])) as unknown as CaseVitals['vitals'],
      news2: null, lastVitalsAt: null, readingCount: 0, sources: []
    };

    const root = respond(empty);

    expect(root.textContent).toContain('No vitals recorded for this case yet');
    expect(root.querySelector('.tile')).toBeNull();
  });

  it('offers a retry when loading fails', () => {
    http.expectOne(`${environment.apiUrl}/cases/${CASE_NUMBER}/vitals`).flush('down', { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).querySelector('[role=alert]')?.textContent).toContain('could not be loaded');
  });
});
