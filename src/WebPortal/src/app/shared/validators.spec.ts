import { isGuid, safeReturnUrl } from './validators';

describe('validators', () => {
  describe('isGuid', () => {
    it('accepts a GUID, in either case and with surrounding spaces', () => {
      expect(isGuid('3fa85f64-5717-4562-b3fc-2c963f66afa6')).toBeTrue();
      expect(isGuid('3FA85F64-5717-4562-B3FC-2C963F66AFA6')).toBeTrue();
      expect(isGuid(' 3fa85f64-5717-4562-b3fc-2c963f66afa6 ')).toBeTrue();
    });

    it('rejects anything else', () => {
      for (const value of ['', null, undefined, 'abc', '3fa85f64-5717-4562-b3fc', '3fa85f64-5717-4562-b3fc-2c963f66afa6x']) {
        expect(isGuid(value)).toBeFalse();
      }
    });
  });

  describe('safeReturnUrl', () => {
    it('keeps a path inside the portal', () => {
      expect(safeReturnUrl('/cases?x=1')).toBe('/cases?x=1');
    });

    it('does not follow a link off the site after sign-in (open redirect)', () => {
      for (const evil of ['https://evil.example', '//evil.example', '/\\evil.example', 'javascript:alert(1)', 'evil']) {
        expect(safeReturnUrl(evil)).toBe('/dashboard');
      }
    });

    it('uses the fallback when there is none', () => {
      expect(safeReturnUrl(null)).toBe('/dashboard');
      expect(safeReturnUrl(undefined, '/home')).toBe('/home');
    });
  });
});
