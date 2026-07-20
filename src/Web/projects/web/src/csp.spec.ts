import { describe, expect, it } from 'vitest';

import {
  applyNonceToPublicHtml,
  buildPublicContentSecurityPolicy,
  CSP_ENFORCING_HEADER,
  CSP_REPORT_ONLY_HEADER,
  resolveCspHeaderName,
  resolveHttpsScriptSource,
  securePublicHtmlResponse,
} from './csp';

const nonce = 'c3RhZ2luZy1yYW5kb20tbm9uY2U';

describe('public CSP configuration', () => {
  it('defaults to report-only and accepts only the two supported header modes', () => {
    expect(resolveCspHeaderName()).toBe(CSP_REPORT_ONLY_HEADER);
    expect(resolveCspHeaderName(` ${CSP_ENFORCING_HEADER} `)).toBe(CSP_ENFORCING_HEADER);
    expect(() => resolveCspHeaderName('X-Custom-Header')).toThrow(/CSP_HEADER/);
  });

  it('accepts a bare analytics hostname and rejects policy injection', () => {
    expect(resolveHttpsScriptSource('STAGING-ANALYTICS.ETIKI.GE')).toBe(
      'https://staging-analytics.etiki.ge',
    );
    expect(resolveHttpsScriptSource('')).toBeUndefined();
    expect(() => resolveHttpsScriptSource('https://analytics.example.com')).toThrow(/UMAMI_HOST/);
    expect(() => resolveHttpsScriptSource("analytics.example.com 'unsafe-inline'")).toThrow(
      /UMAMI_HOST/,
    );
  });

  it('builds an action-source policy around the per-response nonce', () => {
    const policy = buildPublicContentSecurityPolicy(nonce, 'https://staging-analytics.etiki.ge');

    expect(policy).toContain(`script-src 'self' 'nonce-${nonce}'`);
    expect(policy).toContain('https://challenges.cloudflare.com');
    expect(policy).toContain('https://staging-analytics.etiki.ge');
    expect(policy).toContain("script-src-attr 'none'");
    expect(policy).not.toContain("script-src 'self' 'unsafe-inline'");
  });
});

describe('public HTML CSP response', () => {
  it('nonces inline scripts and the Angular root without trusting external scripts', () => {
    const html = [
      '<app-root></app-root>',
      '<script>window.bootstrap = true;</script>',
      '<script type="application/json">{"safe":true}</script>',
      '<script src="main.js"></script>',
    ].join('');

    const secured = applyNonceToPublicHtml(html, nonce);

    expect(secured).toContain(`<app-root ngCspNonce="${nonce}">`);
    expect(secured).toContain(`<script nonce="${nonce}">window.bootstrap`);
    expect(secured).toContain(`<script nonce="${nonce}" type="application/json">`);
    expect(secured).toContain('<script src="main.js"></script>');
    expect(secured).not.toContain(`<script nonce="${nonce}" src="main.js">`);
  });

  it('adds matching CSP and anti-reuse headers to HTML responses', async () => {
    const response = new Response('<app-root></app-root><script>bootstrap()</script>', {
      headers: {
        'Content-Type': 'text/html; charset=utf-8',
        'Content-Length': '54',
      },
    });

    const secured = await securePublicHtmlResponse(
      response,
      nonce,
      CSP_REPORT_ONLY_HEADER,
      'https://analytics.example.com',
    );

    expect(secured.headers.get(CSP_REPORT_ONLY_HEADER)).toContain(`'nonce-${nonce}'`);
    expect(secured.headers.get(CSP_ENFORCING_HEADER)).toBeNull();
    expect(secured.headers.get('Cache-Control')).toBe('private, no-store, no-transform');
    expect(secured.headers.get('Content-Length')).toBeNull();
    expect(await secured.text()).toContain(`<script nonce="${nonce}">bootstrap()`);
  });

  it('leaves non-document responses untouched', async () => {
    const response = new Response('body', {
      headers: { 'Content-Type': 'text/plain' },
    });

    expect(await securePublicHtmlResponse(response, nonce, CSP_REPORT_ONLY_HEADER)).toBe(response);
  });
});
