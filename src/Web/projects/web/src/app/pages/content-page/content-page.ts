import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { ContentPage } from '../../content/content-api';
import { markNotFound } from '../../core/not-found-response';
import { SeoService } from '../../seo.service';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

/**
 * A standalone published page: legal text, the insurance rules, about. The body
 * is HTML the API has already sanitized; Angular sanitizes it again on binding,
 * so neither layer is the only thing standing between content and the reader.
 */
@Component({
  selector: 'app-content-page',
  imports: [RouterLink, SiteFooter, SiteHeader, TranslocoPipe],
  templateUrl: './content-page.html',
})
export class ContentPageComponent {
  protected readonly page = signal<ContentPage | null>(null);

  constructor() {
    const seo = inject(SeoService);
    // Two content pages (e.g. the insurance and visa slugs) share this one
    // component, so navigating between them reuses the instance and only the
    // resolved data changes. Reading the route data stream keeps the view and
    // its metadata in step; the constructor alone would freeze on the first.
    inject(ActivatedRoute)
      .data.pipe(takeUntilDestroyed())
      .subscribe((data) => {
        const page = (data['page'] as ContentPage | null) ?? null;
        this.page.set(page);

        if (page) {
          seo.apply({
            title: page.seoTitle ?? page.title,
            description: page.seoDescription ?? '',
            path: page.slug,
          });
        } else {
          // An unknown or unpublished slug must not be indexed as a real page.
          seo.apply({
            titleKey: 'notFound.title',
            descriptionKey: 'notFound.body',
            path: '',
            robots: 'noindex,follow',
          });
          markNotFound();
        }
      });
  }
}
