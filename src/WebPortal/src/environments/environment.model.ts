export interface Environment {
  production: boolean;
  /** Base URL of the API gateway, without a trailing slash. Empty means "same origin as the portal". */
  gatewayUrl: string;
  /** Credentials pre-filled on the sign-in form. Only ever set in the development environment. */
  devLogin?: { email: string; password: string };
}
