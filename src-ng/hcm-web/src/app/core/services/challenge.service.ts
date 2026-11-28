import { Injectable } from '@angular/core';
import { HttpClient, HttpHeaders, HttpParams } from '@angular/common/http';
import { Observable } from 'rxjs';
import { environment } from '../../../environments/environment';
import {
  ChallengePatient, ChallengePatientPage, ChallengeSummary, OpenHcmsCaseResult, SaveChallengePatient
} from '../models/challenge.models';

/**
 * Calls the HCMS backend-for-frontend under /api/challenge. The browser never talks to
 * the external FHIR server directly and never sees its bearer token.
 */
@Injectable({ providedIn: 'root' })
export class ChallengeService {
  private readonly base = `${environment.apiUrl}/challenge`;

  constructor(private http: HttpClient) {}

  /** One page of patients with NEWS2 risk. Pass pageToken to fetch the next page. */
  search(name: string | null, count = 20, pageToken: string | null = null): Observable<ChallengePatientPage> {
    let params = new HttpParams().set('count', count);
    if (pageToken) params = params.set('pageToken', pageToken);
    else if (name?.trim()) params = params.set('name', name.trim());
    return this.http.get<ChallengePatientPage>(`${this.base}/patients`, { params });
  }

  /** Demographics + current version (used to start an edit). */
  get(id: string): Observable<ChallengePatient> {
    return this.http.get<ChallengePatient>(`${this.base}/patients/${encodeURIComponent(id)}`);
  }

  /** Creates a patient on the FHIR server (201). */
  create(body: SaveChallengePatient): Observable<ChallengePatient> {
    return this.http.post<ChallengePatient>(`${this.base}/patients`, body);
  }

  /** Updates name/gender/DOB with optimistic concurrency (If-Match). 409 = changed by someone else. */
  update(id: string, version: string, body: SaveChallengePatient): Observable<ChallengePatient> {
    const headers = new HttpHeaders({ 'If-Match': `W/"${version}"` });
    return this.http.put<ChallengePatient>(`${this.base}/patients/${encodeURIComponent(id)}`, body, { headers });
  }

  /** Everything for the detail page: one HCMS call → one FHIR batch. */
  summary(id: string): Observable<ChallengeSummary> {
    return this.http.get<ChallengeSummary>(`${this.base}/patients/${encodeURIComponent(id)}/summary`);
  }

  /** Plain-text SBAR handoff for the clipboard. */
  handoff(id: string): Observable<string> {
    return this.http.get(`${this.base}/patients/${encodeURIComponent(id)}/handoff`, { responseType: 'text' });
  }

  /** One-time copy into HCMS + new case. */
  openCase(id: string): Observable<OpenHcmsCaseResult> {
    return this.http.post<OpenHcmsCaseResult>(`${this.base}/patients/${encodeURIComponent(id)}/open-case`, null);
  }
}
