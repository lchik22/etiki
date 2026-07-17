import { Component, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { GuideSummary } from '../../content/content-api';
import { SeoService } from '../../seo.service';
import { SiteFooter } from '../../shared/site-footer/site-footer';
import { SiteHeader } from '../../shared/site-header/site-header';

@Component({
  selector: 'app-guides',
  imports: [RouterLink, SiteFooter, SiteHeader, TranslocoPipe],
  templateUrl: './guides.html',
})
export class GuidesPage {
  protected readonly guides = signal<GuideSummary[]>([]);

  constructor() {
    const seo = inject(SeoService);
    this.guides.set((inject(ActivatedRoute).snapshot.data['guides'] as GuideSummary[]) ?? []);
    seo.apply({
      titleKey: 'guides.metaTitle',
      descriptionKey: 'guides.metaDescription',
      path: 'guides',
    });
    seo.setJsonLd(null);
  }
}
