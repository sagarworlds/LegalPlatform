const GUID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function isGuid(value: string | null | undefined): boolean {
  return !!value && GUID.test(value.trim());
}

/**
 * Accepts only a path inside the portal as a post-sign-in destination. A "returnUrl" query value comes from the address bar,
 * so an absolute or protocol-relative URL would make the sign-in page an open redirect.
 */
export function safeReturnUrl(value: string | null | undefined, fallback = '/dashboard'): string {
  return value && value.startsWith('/') && !value.startsWith('//') && !value.includes('\\') ? value : fallback;
}
