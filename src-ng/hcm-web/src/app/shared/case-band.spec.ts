import { caseBandClass } from './case-band';

describe('caseBandClass', () => {
  it('maps statuses to wristband colours', () => {
    expect(caseBandClass('InProgress')).toBe('open');
    expect(caseBandClass('OnHold')).toBe('pending');
    expect(caseBandClass('Closed')).toBe('closed');
    expect(caseBandClass(undefined)).toBe('');
  });
});
