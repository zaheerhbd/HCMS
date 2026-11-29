import { apiErrorMessage, describeLastLogin, initialsOf, roleInfo } from './user-roles';

describe('user-roles helpers', () => {
  it('maps role names to labels and falls back for unknown roles', () => {
    expect(roleInfo('CareCoordinator').label).toBe('Care coordinator');
    expect(roleInfo('Mystery').label).toBe('Mystery');
  });

  it('builds initials from names, or from the username when names are empty', () => {
    expect(initialsOf('Sarah', 'Jones', 'sarah.jones')).toBe('SJ');
    expect(initialsOf('', '', 'admin')).toBe('AD');
  });

  it('describes last sign-in relative to now', () => {
    const now = new Date(2026, 10, 29, 12, 0);
    expect(describeLastLogin(null, now)).toBe('Never');
    expect(describeLastLogin(new Date(2026, 10, 29, 8, 2).toISOString(), now)).toContain('Today');
    expect(describeLastLogin(new Date(2026, 10, 28, 20, 0).toISOString(), now)).toBe('Yesterday');
    expect(describeLastLogin(new Date(2026, 9, 2).toISOString(), now)).toContain('2026');
  });

  it('prefers the ProblemDetails detail for error messages', () => {
    expect(apiErrorMessage({ error: { detail: 'You can\'t deactivate your own account.' } }, 'x'))
      .toBe('You can\'t deactivate your own account.');
    expect(apiErrorMessage({}, 'Something went wrong')).toBe('Something went wrong');
  });
});
