import { DOCUMENT, Injectable, inject } from '@angular/core';
import { Meta, Title } from '@angular/platform-browser';
import { TranslocoService } from '@jsverse/transloco';

import { environment } from '../environments/environment';
import { DEFAULT_LOCALE, SUPPORTED_LOCALES } from './locales';

/**
 * Serializes structured data for embedding in a script element.
 *
 * JSON escaping alone is not enough here: a title containing a closing script
 * tag would end the element and turn the rest of the value into markup once the
 * document is serialized. Escaping every "<" to its unicode form prevents that,
 * and JSON parsers read the escape straight back as "<", so consumers of the
 * structured data see the original text.
 */
function serializeJsonLd(data: object): string {
  return JSON.stringify(data).replace(/</g, '\\u003c');
}

export interface PageSeo {
  /** Translation key for the document title; ignored when `title` is set. */
  titleKey?: string;
  /** Literal document title for data-driven pages (e.g. a route name). */
  title?: string;
  /** Translation key for the meta description; ignored when `description` is set. */
  descriptionKey?: string;
  /** Literal meta description for data-driven pages (e.g. a route summary). */
  description?: string;
  /** Locale-relative path of the page ('' for home, 'routes/kazbegi', ...). */
  path: string;
  /** Indexing directive; private/account-like pages set noindex explicitly. */
  robots?: string;
}

/**
 * Sets per-page title, meta description, canonical, and hreflang alternates.
 * Runs during server rendering so the tags are present in the initial HTML.
 */
@Injectable({ providedIn: 'root' })
export class SeoService {
  private readonly title = inject(Title);
  private readonly meta = inject(Meta);
  private readonly transloco = inject(TranslocoService);
  private readonly document = inject(DOCUMENT);

  apply(seo: PageSeo): void {
    const title = seo.title ?? (seo.titleKey ? this.transloco.translate(seo.titleKey) : '');
    const description =
      seo.description ?? (seo.descriptionKey ? this.transloco.translate(seo.descriptionKey) : '');
    this.title.setTitle(title ?? '');
    this.meta.updateTag({ name: 'description', content: description ?? '' });
    this.meta.updateTag({ name: 'robots', content: seo.robots ?? 'index,follow' });

    const suffix = seo.path ? `/${seo.path}` : '';
    this.setLink('canonical', undefined, this.absoluteUrl(this.transloco.getActiveLang(), suffix));
    for (const locale of SUPPORTED_LOCALES) {
      this.setLink('alternate', locale, this.absoluteUrl(locale, suffix));
    }
    // Search engines fall back to x-default for locales the site does not serve.
    this.setLink('alternate', 'x-default', this.absoluteUrl(DEFAULT_LOCALE, suffix));
  }

  /**
   * Publishes structured data for the current page, replacing whatever the
   * previous page left behind. Passing null clears it, so a page without
   * structured data cannot inherit the last page's.
   */
  setJsonLd(data: object | null): void {
    const id = 'page-jsonld';
    this.document.getElementById(id)?.remove();
    if (data === null) {
      return;
    }

    const script = this.document.createElement('script');
    script.id = id;
    script.type = 'application/ld+json';
    script.textContent = serializeJsonLd(data);
    this.document.head.appendChild(script);
  }

  absoluteUrlFor(path: string): string {
    return this.absoluteUrl(this.transloco.getActiveLang(), path ? `/${path}` : '');
  }

  private absoluteUrl(locale: string, suffix: string): string {
    return `${environment.publicBaseUrl}/${locale}${suffix}`;
  }

  private setLink(rel: string, hreflang: string | undefined, href: string): void {
    const selector =
      hreflang === undefined ? `link[rel="${rel}"]` : `link[rel="${rel}"][hreflang="${hreflang}"]`;
    let link = this.document.head.querySelector<HTMLLinkElement>(selector);
    if (!link) {
      link = this.document.createElement('link');
      link.rel = rel;
      if (hreflang !== undefined) {
        link.hreflang = hreflang;
      }
      this.document.head.appendChild(link);
    }
    link.href = href;
  }
}
