import { DOCUMENT, Injectable, inject } from '@angular/core';
import { Meta, Title } from '@angular/platform-browser';
import { TranslocoService } from '@jsverse/transloco';

import { environment } from '../environments/environment';
import { DEFAULT_LOCALE, SUPPORTED_LOCALES } from './locales';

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
