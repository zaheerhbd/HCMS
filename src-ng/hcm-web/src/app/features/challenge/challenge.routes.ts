import { Routes } from '@angular/router';

// Lazy-loaded FHIR Connect area (code folder still named 'challenge'). One route keeps the split-view workspace alive while
// the selected patient changes via ?id=… (bound to the component's `id` input).
export const CHALLENGE_ROUTES: Routes = [
  { path: '', redirectTo: 'patients', pathMatch: 'full' },
  {
    path: 'patients',
    loadComponent: () => import('./challenge-workspace/challenge-workspace.component').then(m => m.ChallengeWorkspaceComponent)
  }
];
