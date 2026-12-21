import { CurrentUser } from './models';

/** The claims IdentityService puts in an access token (names as written by the JWT handler). */
export interface JwtPayload {
  nameid?: string;
  email?: string;
  firstName?: string;
  lastName?: string;
  organizationId?: string;
  /** A string for one role, an array for several. */
  role?: string | string[];
  exp?: number;
}

/**
 * Reads the payload of a JWT. It does not verify the signature: the portal only uses the claims to decide what to show,
 * and every service validates the token itself on every request.
 */
export function decodeJwt(token: string): JwtPayload | null {
  try {
    const payload = token.split('.')[1];
    if (!payload) {
      return null;
    }

    const base64 = payload.replace(/-/g, '+').replace(/_/g, '/');
    const bytes = Uint8Array.from(atob(base64.padEnd(Math.ceil(base64.length / 4) * 4, '=')), (c) => c.charCodeAt(0));
    return JSON.parse(new TextDecoder().decode(bytes)) as JwtPayload;
  } catch {
    return null;
  }
}

export function toCurrentUser(payload: JwtPayload): CurrentUser | null {
  if (!payload.nameid) {
    return null;
  }

  const roles = payload.role === undefined ? [] : Array.isArray(payload.role) ? payload.role : [payload.role];
  const fullName = [payload.firstName, payload.lastName].filter((part) => !!part).join(' ');

  return {
    id: payload.nameid,
    email: payload.email ?? '',
    displayName: fullName || payload.email || payload.nameid,
    tenantId: payload.organizationId ?? null,
    roles,
  };
}

/** True when the token has expired, or will within skewSeconds seconds. */
export function isExpired(payload: JwtPayload, skewSeconds = 30, nowMs = Date.now()): boolean {
  return payload.exp === undefined || payload.exp * 1000 - skewSeconds * 1000 <= nowMs;
}
