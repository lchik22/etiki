import { TestBed } from '@angular/core/testing';
import { provideTransloco, TranslocoService } from '@jsverse/transloco';
import { of } from 'rxjs';

import { environment } from '../environments/environment';
import { SeoService } from './seo.service';

class StubLoader {
  getTranslation() {
    return of({});
  }
}

describe('SeoService', () => {
  let seo: SeoService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        SeoService,
        provideTransloco({
          config: { availableLangs: ['en'], defaultLang: 'en', reRenderOnLangChange: false },
          loader: StubLoader,
        }),
      ],
    });
    TestBed.inject(TranslocoService).setActiveLang('en');
    seo = TestBed.inject(SeoService);
    document.getElementById('page-jsonld')?.remove();
    document.getElementById('org-jsonld')?.remove();
  });

  function jsonLdElement(): HTMLScriptElement | null {
    return document.getElementById('page-jsonld') as HTMLScriptElement | null;
  }

  function metaContent(selector: string): string | null {
    return document.querySelector(`meta[${selector}]`)?.getAttribute('content') ?? null;
  }

  it('publishes structured data as a parseable script', () => {
    seo.setJsonLd({ '@type': 'Article', headline: 'Money and ATMs' });

    const element = jsonLdElement()!;
    expect(element.type).toBe('application/ld+json');
    expect(JSON.parse(element.textContent!)).toEqual({
      '@type': 'Article',
      headline: 'Money and ATMs',
    });
  });

  /**
   * An author controls the title, so it must not be able to close the script
   * element and turn the rest of the document into markup.
   */
  it('escapes markup so authored text cannot break out of the script element', () => {
    seo.setJsonLd({
      '@type': 'Article',
      headline: '</script><script>alert(1)</script>',
    });

    const raw = jsonLdElement()!.textContent!;
    expect(raw).not.toContain('</script>');
    expect(raw).toContain('\\u003c');
    // The escape is transparent: consumers still read the original text.
    expect(JSON.parse(raw).headline).toBe('</script><script>alert(1)</script>');
  });

  it('clears structured data so a page cannot inherit the previous one', () => {
    seo.setJsonLd({ '@type': 'Article', headline: 'Money and ATMs' });
    expect(jsonLdElement()).not.toBeNull();

    seo.setJsonLd(null);

    expect(jsonLdElement()).toBeNull();
  });

  it('replaces structured data rather than appending a second block', () => {
    seo.setJsonLd({ '@type': 'Article', headline: 'First' });
    seo.setJsonLd({ '@type': 'Article', headline: 'Second' });

    expect(document.querySelectorAll('script[type="application/ld+json"]').length).toBe(1);
    expect(JSON.parse(jsonLdElement()!.textContent!).headline).toBe('Second');
  });

  it('sets the social-share tags alongside the basic metadata', () => {
    seo.apply({
      title: 'Kazbegi Day Trip',
      description: 'A day in the mountains.',
      path: 'routes/kazbegi',
    });

    expect(metaContent('property="og:title"')).toBe('Kazbegi Day Trip');
    expect(metaContent('property="og:description"')).toBe('A day in the mountains.');
    expect(metaContent('property="og:type"')).toBe('website');
    expect(metaContent('property="og:url"')).toBe(
      `${environment.publicBaseUrl}/en/routes/kazbegi`,
    );
    expect(metaContent('name="twitter:card"')).toBe('summary');
    expect(metaContent('name="twitter:title"')).toBe('Kazbegi Day Trip');
  });

  it('marks editorial articles as such', () => {
    seo.apply({ title: 'Money and ATMs', path: 'guides/money', type: 'article' });

    expect(metaContent('property="og:type"')).toBe('article');
  });

  it('absolutizes a root-relative share image and drops it for the next page', () => {
    seo.apply({ title: 'Driver', path: 'drivers/1', image: '/media/images/a/800.webp' });

    expect(metaContent('property="og:image"')).toBe(
      `${environment.publicBaseUrl}/media/images/a/800.webp`,
    );
    expect(metaContent('name="twitter:image"')).toBe(
      `${environment.publicBaseUrl}/media/images/a/800.webp`,
    );

    seo.apply({ title: 'Drivers', path: 'drivers' });

    expect(metaContent('property="og:image"')).toBeNull();
    expect(metaContent('name="twitter:image"')).toBeNull();
  });

  it('resets page structured data on apply, so pages without any cannot inherit', () => {
    seo.setJsonLd({ '@type': 'Article', headline: 'Left behind' });

    seo.apply({ title: 'Drivers', path: 'drivers' });

    expect(jsonLdElement()).toBeNull();
  });

  it('keeps the organization identity separate from page structured data', () => {
    seo.setOrganizationJsonLd();
    seo.apply({ title: 'Drivers', path: 'drivers' });

    const org = document.getElementById('org-jsonld') as HTMLScriptElement;
    expect(org).not.toBeNull();
    const data = JSON.parse(org.textContent!);
    expect(data['@type']).toBe('Organization');
    expect(data.url).toBe(environment.publicBaseUrl);
  });
});
