/**
 * Production build values. Deployment injects real values (Sentry DSN, release,
 * public base URL, contact channels) at image build time; empty strings disable
 * the integration or hide the affordance that would use it.
 */
export const environment = {
  production: true,
  publicBaseUrl: 'http://localhost:4000',
  sentryDsn: '',
  sentryRelease: '',
  turnstileSiteKey: '',
  whatsappNumber: '',
  contactEmail: '',
  umamiScriptUrl: '',
  umamiWebsiteId: '',
};
