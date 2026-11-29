// Role metadata shown in the Users and roles screen.
// The names must match RoleNames on the API (HCM.Domain/Entities/Role.cs).

export interface RoleInfo {
  name: string;
  label: string;
  description: string;
  chipClass: string;   // global .chip modifier from styles.scss
}

export const ROLES: readonly RoleInfo[] = [
  { name: 'Admin', label: 'Admin', description: 'Everything, including users and the audit log', chipClass: 'crit' },
  { name: 'Supervisor', label: 'Supervisor', description: 'Reassigns cases and approves escalations', chipClass: 'warn' },
  { name: 'CareCoordinator', label: 'Care coordinator', description: 'Creates cases, tasks, notes and appointments', chipClass: 'teal' },
  { name: 'Clinician', label: 'Clinician', description: 'Works on assigned cases and adds notes', chipClass: 'ok' },
  { name: 'ReadOnly', label: 'Read only', description: 'Views patients, cases and documents', chipClass: '' }
];

export const MIN_PASSWORD_LENGTH = 8;

// Returns display info for a role name; unknown names fall back to a plain chip
export function roleInfo(name: string): RoleInfo {
  return ROLES.find(role => role.name === name) ?? { name, label: name, description: '', chipClass: '' };
}

// Two-letter initials for the avatar, e.g. "Sarah Jones" → "SJ"
export function initialsOf(firstName: string, lastName: string, username: string): string {
  const fromName = `${firstName.charAt(0)}${lastName.charAt(0)}`.trim();
  return (fromName || username.slice(0, 2)).toUpperCase();
}

// Friendly relative time for "Last sign-in": "Today, 08:02", "Yesterday", "27 Nov 2026" or "Never"
export function describeLastLogin(isoDate: string | null, now: Date = new Date()): string {
  if (!isoDate) return 'Never';
  const date = new Date(isoDate);
  const startOfToday = new Date(now.getFullYear(), now.getMonth(), now.getDate());
  const startOfDate = new Date(date.getFullYear(), date.getMonth(), date.getDate());
  const dayDiff = Math.round((startOfToday.getTime() - startOfDate.getTime()) / 86_400_000);

  if (dayDiff === 0) return `Today, ${date.toLocaleTimeString([], { hour: '2-digit', minute: '2-digit' })}`;
  if (dayDiff === 1) return 'Yesterday';
  return date.toLocaleDateString([], { day: 'numeric', month: 'short', year: 'numeric' });
}

// Pulls a readable message out of an API error (ProblemDetails detail, or a fallback)
export function apiErrorMessage(error: unknown, fallback: string): string {
  const body = (error as { error?: { detail?: string; title?: string } } | null)?.error;
  return body?.detail || body?.title || fallback;
}
