import { ComponentFixture } from '@angular/core/testing';

function base64Url(value: unknown): string {
  const bytes = new TextEncoder().encode(JSON.stringify(value));
  let binary = '';
  bytes.forEach((byte) => (binary += String.fromCharCode(byte)));
  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}

/** An unsigned JWT with the given claims, which is all the portal ever reads (the services verify signatures). */
export function fakeJwt(claims: Record<string, unknown>): string {
  return `${base64Url({ alg: 'HS256', typ: 'JWT' })}.${base64Url(claims)}.signature`;
}

/** Claims as IdentityService writes them. */
export function userClaims(overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    nameid: '11111111-1111-1111-1111-111111111111',
    email: 'jane@firm.com',
    firstName: 'Jane',
    lastName: 'Doe',
    organizationId: '3fa85f64-5717-4562-b3fc-2c963f66afa6',
    role: 'Attorney',
    exp: Math.floor(Date.now() / 1000) + 3600,
    ...overrides,
  };
}

export function memoryStorage(initial: Record<string, string> = {}): Storage {
  const data = new Map(Object.entries(initial));
  return {
    get length() {
      return data.size;
    },
    clear: () => data.clear(),
    getItem: (key: string) => data.get(key) ?? null,
    key: (index: number) => [...data.keys()][index] ?? null,
    removeItem: (key: string) => void data.delete(key),
    setItem: (key: string, value: string) => void data.set(key, value),
  };
}

/**
 * Lets pending change detection and forms work finish. Template-driven forms register their controls and write model values
 * to the DOM in microtasks, so a test has to wait for them before typing into a field or reading a value back.
 */
export async function settle(fixture: ComponentFixture<unknown>): Promise<void> {
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
}

/** Types into an input/select/textarea the way a user would, then lets Angular's forms pick the value up. */
export async function setValue(fixture: ComponentFixture<unknown>, selector: string, value: string): Promise<void> {
  const element = fixture.nativeElement.querySelector(selector) as HTMLInputElement | HTMLSelectElement | HTMLTextAreaElement | null;
  if (!element) {
    throw new Error(`No element matches "${selector}".`);
  }
  element.value = value;
  element.dispatchEvent(new Event(element instanceof HTMLSelectElement ? 'change' : 'input'));
  await settle(fixture);
}

export function click(fixture: ComponentFixture<unknown>, selector: string): void {
  const element = fixture.nativeElement.querySelector(selector) as HTMLElement | null;
  if (!element) {
    throw new Error(`No element matches "${selector}".`);
  }
  element.click();
  fixture.detectChanges();
}

export function text(fixture: ComponentFixture<unknown>, selector?: string): string {
  const element = selector ? (fixture.nativeElement.querySelector(selector) as HTMLElement | null) : (fixture.nativeElement as HTMLElement);
  return (element?.textContent ?? '').replace(/\s+/g, ' ').trim();
}

export function all(fixture: ComponentFixture<unknown>, selector: string): HTMLElement[] {
  return Array.from((fixture.nativeElement as HTMLElement).querySelectorAll<HTMLElement>(selector));
}

/** Gives a file input a file, the way choosing one in the browser's file dialog does. */
export function chooseFile(fixture: ComponentFixture<unknown>, selector: string, file: File): void {
  const input = fixture.nativeElement.querySelector(selector) as HTMLInputElement;
  const transfer = new DataTransfer();
  transfer.items.add(file);
  input.files = transfer.files;
  input.dispatchEvent(new Event('change'));
  fixture.detectChanges();
}
