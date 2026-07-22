/**
 * Production build values. Deployment injects real values (Sentry DSN,
 * release) at image build time; empty strings disable the integration.
 */
export const environment = {
  production: true,
  publicBaseUrl: 'http://localhost:4000',
  sentryDsn: '',
  sentryRelease: '',
  turnstileSiteKey: '',
};
