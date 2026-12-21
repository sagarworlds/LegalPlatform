import { Environment } from './environment.model';

export const environment: Environment = {
  production: true,
  // Replace with the public URL of the gateway, or leave empty when the portal is served from the same origin as the API.
  gatewayUrl: 'https://api.yourdomain.com',
};
