import { Component, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { ContentPage } from '../../content/content-api';
import { SeoService } from '../../seo.service';
import { SiteHeader } from '../../shared/site-header/site-header';

@Component({
  selector: 'app-guide-detail',
  imports: [RouterLink, SiteHeader, TranslocoPipe],
  templateUrl: './guide-detail.html',
})
export class GuideDetailPage {
  protected readonly guide = signal<ContentPage | null>(null);

  constructor() {
    const seo = inject(SeoService);
    const guide = inject(ActivatedRoute).snapshot.data['guide'] as ContentPage | null;
    this.guide.set(guide);

    if (!guide) {
      seo.apply({
        titleKey: 'notFound.title',
        descriptionKey: 'notFound.body',
        path: '',
        robots: 'noindex,follow',
      });
      seo.setJsonLd(null);
      return;
    }

    seo.apply({
      title: guide.seoTitle ?? guide.title,
      description: guide.seoDescription ?? '',
      path: `guides/${guide.slug}`,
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
  }
}
