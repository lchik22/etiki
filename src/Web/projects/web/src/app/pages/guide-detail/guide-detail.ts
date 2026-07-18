import { Component, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { ContentPage } from '../../content/content-api';
import { markNotFound } from '../../core/not-found-response';
import { SeoService } from '../../seo.service';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

@Component({
  selector: 'app-guide-detail',
  imports: [RouterLink, SiteFooter, SiteHeader, TranslocoPipe],
  templateUrl: './guide-detail.html',
})
export class GuideDetailPage {
  protected readonly guide = signal<ContentPage | null>(null);

  constructor() {
    const seo = inject(SeoService);
    // One component serves every guide slug, so navigating guide → guide reuses
    // the instance with only new resolved data. Read the route data stream so
    // the body and its Article metadata refresh instead of freezing on the first.
    inject(ActivatedRoute)
      .data.pipe(takeUntilDestroyed())
      .subscribe((data) => {
        const guide = (data['guide'] as ContentPage | null) ?? null;
        this.guide.set(guide);

        if (!guide) {
          seo.apply({
            titleKey: 'notFound.title',
            descriptionKey: 'notFound.body',
            path: '',
            robots: 'noindex,follow',
          });
          markNotFound();
          return;
        }

        seo.apply({
          title: guide.seoTitle ?? guide.title,
          description: guide.seoDescription ?? '',
          path: `guides/${guide.slug}`,
          type: 'article',
        });
        seo.setJsonLd({
          '@context': 'https://schema.org',
          '@type': 'Article',
          headline: guide.title,
          ...(guide.seoDescription ? { description: guide.seoDescription } : {}),
          ...(guide.publishedAtUtc ? { datePublished: guide.publishedAtUtc } : {}),
          dateModified: guide.updatedAtUtc,
          inLanguage: guide.locale,
          mainEntityOfPage: seo.absoluteUrlFor(`guides/${guide.slug}`),
        });
      });
  }
}
