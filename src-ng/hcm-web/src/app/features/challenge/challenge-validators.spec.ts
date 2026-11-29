import { FormControl } from '@angular/forms';
import { birthDateValidator, fhirGenderValidator, givenNamesValidator, splitGivenNames, todayIso } from './challenge-validators';

describe('challenge validators', () => {
  const fixedToday = () => '2026-11-28';
  const birthDate = (value: string) => birthDateValidator(fixedToday)(new FormControl(value));

  describe('birthDateValidator', () => {
    it('allows today', () => expect(birthDate('2026-11-28')).toBeNull());
    it('rejects tomorrow', () => expect(birthDate('2026-11-29')).toEqual({ futureDate: true }));
    it('allows 1900-01-01', () => expect(birthDate('1900-01-01')).toBeNull());
    it('rejects 1899-12-31', () => expect(birthDate('1899-12-31')).toEqual({ tooOld: true }));
    it('rejects impossible dates', () => expect(birthDate('1985-02-30')).toEqual({ dateFormat: true }));
    it('rejects non-ISO text', () => expect(birthDate('12/04/1985')).toEqual({ dateFormat: true }));
    it('leaves empty values to required', () => expect(birthDate('')).toBeNull());
  });

  describe('fhirGenderValidator', () => {
    ['male', 'female', 'other', 'unknown'].forEach(code =>
      it(`allows ${code}`, () => expect(fhirGenderValidator(new FormControl(code))).toBeNull()));
    ['Male', 'M', 'nonbinary'].forEach(code =>
      it(`rejects ${code}`, () => expect(fhirGenderValidator(new FormControl(code))).toEqual({ fhirGender: true })));
  });

  describe('given names', () => {
    it('splits on whitespace', () => expect(splitGivenNames('  Amara   Grace ')).toEqual(['Amara', 'Grace']));
    it('requires at least one name', () => expect(givenNamesValidator(new FormControl('   '))).toEqual({ required: true }));
    it('accepts one name', () => expect(givenNamesValidator(new FormControl('Amara'))).toBeNull());
  });

  it('todayIso pads month and day', () => expect(todayIso(new Date(2026, 0, 5))).toBe('2026-01-05'));
});
