import { Environment } from './environment.model';

export const environment: Environment = {
  production: false,
  gatewayUrl: 'http://localhost:5000',
  // The administrator IdentityService seeds in the Development environment (see src/Services/IdentityService/appsettings.Development.json).
  devLogin: { email: 'admin@legal.com', password: 'devpassword123' },
};
