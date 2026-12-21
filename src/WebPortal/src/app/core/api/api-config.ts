import { InjectionToken } from '@angular/core';
import { environment } from '../../../environments/environment';

/** Base URL of the API gateway (no trailing slash). Overridable so tests and deployments can point elsewhere. */
export const GATEWAY_URL = new InjectionToken<string>('GATEWAY_URL', {
  providedIn: 'root',
  factory: () => environment.gatewayUrl,
});

export function apiUrl(gatewayUrl: string, path: string): string {
  return `${gatewayUrl}${path}`;
}
