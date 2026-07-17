export const environment = {
  production: false,
  publicBaseUrl: 'http://localhost:4200',
  sentryDsn: '',
  sentryRelease: '',
  turnstileSiteKey: '1x00000000000000000000AA',
  // TODO(lasha): the real WhatsApp number and contact mailbox. The number is
  // digits only, country code first, with no "+", spaces, or punctuation.
  // Empty values hide the affordance rather than rendering a dead link.
  whatsappNumber: '',
  contactEmail: '',
};
