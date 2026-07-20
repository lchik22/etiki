export const CSP_REPORT_ONLY_HEADER = 'Content-Security-Policy-Report-Only';
export const CSP_ENFORCING_HEADER = 'Content-Security-Policy';

export type CspHeaderName = typeof CSP_REPORT_ONLY_HEADER | typeof CSP_ENFORCING_HEADER;

const HTML_CACHE_CONTROL = 'private, no-store, no-transform';
const NONCE_PATTERN = /^[A-Za-z0-9_-]{20,}$/;

export function resolveCspHeaderName(configuredValue?: string): CspHeaderName {
  const value = configuredValue?.trim() || CSP_REPORT_ONLY_HEADER;

  if (value === CSP_REPORT_ONLY_HEADER || value === CSP_ENFORCING_HEADER) {
    return value;
  }

  throw new Error(`CSP_HEADER must be ${CSP_REPORT_ONLY_HEADER} or ${CSP_ENFORCING_HEADER}.`);
}

export function resolveHttpsScriptSource(hostname?: string): string | undefined {
  const value = hostname?.trim().toLowerCase();
  if (!value) {
    return undefined;
  }

  if (!/^[a-z0-9.-]+$/.test(value) || value.startsWith('.') || value.endsWith('.')) {
    throw new Error('UMAMI_HOST must be a hostname without a scheme, port, or path.');
  }

  const url = new URL(`https://${value}`);
  if (url.hostname !== value || url.port || url.pathname !== '/') {
    throw new Error('UMAMI_HOST must be a hostname without a scheme, port, or path.');
  }

  return url.origin;
}

export function buildPublicContentSecurityPolicy(
  nonce: string,
  analyticsScriptSource?: string,
): string {
  if (!NONCE_PATTERN.test(nonce)) {
    throw new Error('The CSP nonce must be an unpredictable base64url value.');
  }

  const scriptSources = ["'self'", `'nonce-${nonce}'`, 'https://challenges.cloudflare.com'];
  if (analyticsScriptSource) {
    scriptSources.push(analyticsScriptSource);
  }

  return [
    "default-src 'self'",
    `script-src ${scriptSources.join(' ')}`,
    "script-src-attr 'none'",
    'frame-src https://challenges.cloudflare.com',
    "img-src 'self' data: https://*.tile.openstreetmap.org",
    "style-src 'self' 'unsafe-inline'",
    "font-src 'self'",
    "connect-src 'self' https:",
    "object-src 'none'",
    "form-action 'self'",
    "frame-ancestors 'none'",
    "base-uri 'self'",
  ].join('; ');
}

export function applyNonceToPublicHtml(html: string, nonce: string): string {
  if (!NONCE_PATTERN.test(nonce)) {
    throw new Error('The CSP nonce must be an unpredictable base64url value.');
  }

  const withRootNonce = html.replace(/<app-root\b([^>]*)>/i, (tag, attributes: string) =>
    /(?:^|\s)ngcspnonce\s*=/i.test(attributes)
      ? tag
      : `<app-root ngCspNonce="${nonce}"${attributes}>`,
  );

  return withRootNonce.replace(/<script\b([^>]*)>/gi, (tag, attributes: string) => {
    const hasSource = /(?:^|\s)src\s*=/i.test(attributes);
    const hasNonce = /(?:^|\s)nonce\s*=/i.test(attributes);
    return hasSource || hasNonce ? tag : `<script nonce="${nonce}"${attributes}>`;
  });
}

export async function securePublicHtmlResponse(
  response: Response,
  nonce: string,
  headerName: CspHeaderName,
  analyticsScriptSource?: string,
): Promise<Response> {
  const contentType = response.headers.get('content-type');
  if (!contentType?.toLowerCase().includes('text/html')) {
    return response;
  }

  const html = applyNonceToPublicHtml(await response.text(), nonce);
  const headers = new Headers(response.headers);
  headers.delete('content-length');
  headers.delete(CSP_REPORT_ONLY_HEADER);
  headers.delete(CSP_ENFORCING_HEADER);
  headers.set(headerName, buildPublicContentSecurityPolicy(nonce, analyticsScriptSource));
  headers.set('Cache-Control', HTML_CACHE_CONTROL);

  return new Response(html, {
    status: response.status,
    statusText: response.statusText,
    headers,
  });
}
