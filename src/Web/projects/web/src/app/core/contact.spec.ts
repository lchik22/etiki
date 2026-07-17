import { describe, expect, it } from 'vitest';

import { emailAddressFrom, emailLinkFrom, whatsAppLinkFrom } from './contact';

describe('whatsAppLinkFrom', () => {
  it('builds a wa.me link from a configured number', () => {
    expect(whatsAppLinkFrom('995555123456')).toBe('https://wa.me/995555123456');
  });

  it('strips punctuation and spaces the number may carry', () => {
    expect(whatsAppLinkFrom('+995 555 12-34-56')).toBe('https://wa.me/995555123456');
  });

  it('yields no link when the number is unset', () => {
    expect(whatsAppLinkFrom('')).toBeNull();
  });

  it('yields no link when the number has no digits', () => {
    expect(whatsAppLinkFrom('+ - ()')).toBeNull();
  });
});

describe('email helpers', () => {
  it('build a mailto link and expose the address when configured', () => {
    expect(emailLinkFrom('hello@example.test')).toBe('mailto:hello@example.test');
    expect(emailAddressFrom('hello@example.test')).toBe('hello@example.test');
  });

  it('trim surrounding whitespace', () => {
    expect(emailLinkFrom('  hello@example.test  ')).toBe('mailto:hello@example.test');
    expect(emailAddressFrom('  hello@example.test  ')).toBe('hello@example.test');
  });

  it('yield null when the address is unset', () => {
    expect(emailLinkFrom('  ')).toBeNull();
    expect(emailAddressFrom('  ')).toBeNull();
  });
});
