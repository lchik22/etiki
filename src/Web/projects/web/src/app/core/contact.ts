import { environment } from '../../environments/environment';

/**
 * The contact channels, resolved from build-time configuration.
 *
 * A channel that is not configured has no link at all: callers check for null
 * and render nothing, so a missing value hides the affordance instead of
 * producing a link that reaches no one.
 *
 * The pure `*From` helpers hold the logic so it can be tested against literal
 * values; the exported accessors are thin readers of the environment.
 */

/** Builds a wa.me link, or null. Anything but digits would make wa.me reject it. */
export function whatsAppLinkFrom(raw: string): string | null {
  const digits = raw.replace(/\D/g, '');
  return digits.length > 0 ? `https://wa.me/${digits}` : null;
}

/** Builds a mailto link from a trimmed address, or null when there is none. */
export function emailLinkFrom(raw: string): string | null {
  const address = raw.trim();
  return address ? `mailto:${address}` : null;
}

/** The trimmed address for display, or null when there is none. */
export function emailAddressFrom(raw: string): string | null {
  return raw.trim() || null;
}

export function whatsAppLink(): string | null {
  return whatsAppLinkFrom(environment.whatsappNumber);
}

export function emailLink(): string | null {
  return emailLinkFrom(environment.contactEmail);
}

export function emailAddress(): string | null {
  return emailAddressFrom(environment.contactEmail);
}
