/**
 * Locales served under the URL prefix (`/en/...`). The public site launches
 * EN-only; adding a locale means adding it here plus its translation file —
 * routing, hreflang, and Transloco all derive from this list.
 */
export const SUPPORTED_LOCALES = ['en'] as const;

export const DEFAULT_LOCALE = 'en';

export type SupportedLocale = (typeof SUPPORTED_LOCALES)[number];

export function isSupportedLocale(value: string): value is SupportedLocale {
  return (SUPPORTED_LOCALES as readonly string[]).includes(value);
}
