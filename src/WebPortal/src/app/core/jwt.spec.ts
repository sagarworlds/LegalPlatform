import { fakeJwt, userClaims } from '../testing/helpers';
import { decodeJwt, isExpired, toCurrentUser } from './jwt';

describe('jwt', () => {
  describe('decodeJwt', () => {
    it('reads the claims of a token', () => {
      const payload = decodeJwt(fakeJwt(userClaims({ email: 'a@b.c' })));

      expect(payload?.email).toBe('a@b.c');
      expect(payload?.nameid).toBe('11111111-1111-1111-1111-111111111111');
    });

    it('handles non-ASCII names (UTF-8, not Latin-1)', () => {
      const payload = decodeJwt(fakeJwt(userClaims({ firstName: 'Zoë', lastName: 'Müller-Łukasiewicz' })));

      expect(payload?.firstName).toBe('Zoë');
      expect(payload?.lastName).toBe('Müller-Łukasiewicz');
    });

    it('returns null for anything that is not a token', () => {
      expect(decodeJwt('')).toBeNull();
      expect(decodeJwt('not-a-token')).toBeNull();
      expect(decodeJwt('a.%%%.c')).toBeNull();
      expect(decodeJwt('a.bm90IGpzb24.c')).toBeNull();
    });
  });

  describe('toCurrentUser', () => {
    it('maps the claims to a user with a single role', () => {
      const user = toCurrentUser(decodeJwt(fakeJwt(userClaims()))!);

      expect(user).toEqual({
        id: '11111111-1111-1111-1111-111111111111',
        email: 'jane@firm.com',
        displayName: 'Jane Doe',
        tenantId: '3fa85f64-5717-4562-b3fc-2c963f66afa6',
        roles: ['Attorney'],
      });
    });

    it('reads several roles, which the token writes as an array', () => {
      const user = toCurrentUser(decodeJwt(fakeJwt(userClaims({ role: ['Attorney', 'SystemAdmin'] })))!);

      expect(user?.roles).toEqual(['Attorney', 'SystemAdmin']);
    });

    it('treats a missing organization as no organization, and missing roles as none', () => {
      const claims = userClaims();
      delete claims['organizationId'];
      delete claims['role'];

      const user = toCurrentUser(decodeJwt(fakeJwt(claims))!);

      expect(user?.tenantId).toBeNull();
      expect(user?.roles).toEqual([]);
    });

    it('falls back to the email, then the id, for the display name', () => {
      expect(toCurrentUser(decodeJwt(fakeJwt(userClaims({ firstName: '', lastName: '' })))!)?.displayName).toBe('jane@firm.com');
      expect(toCurrentUser({ nameid: 'abc' })?.displayName).toBe('abc');
    });

    it('has no user without a subject', () => {
      expect(toCurrentUser({ email: 'x@y.z' })).toBeNull();
    });
  });

  describe('isExpired', () => {
    const now = 1_700_000_000_000;

    it('is true after the expiry and false before it', () => {
      expect(isExpired({ exp: now / 1000 - 1 }, 0, now)).toBeTrue();
      expect(isExpired({ exp: now / 1000 + 60 }, 0, now)).toBeFalse();
    });

    it('counts a token that is about to expire as expired', () => {
      expect(isExpired({ exp: now / 1000 + 10 }, 30, now)).toBeTrue();
    });

    it('treats a token without an expiry as expired rather than valid forever', () => {
      expect(isExpired({}, 0, now)).toBeTrue();
    });
  });
});
