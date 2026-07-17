import { TestBed } from '@angular/core/testing';
import { provideTransloco, TranslocoService } from '@jsverse/transloco';
import { of } from 'rxjs';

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
  });

  function jsonLdElement(): HTMLScriptElement | null {
    return document.getElementById('page-jsonld') as HTMLScriptElement | null;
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
});
