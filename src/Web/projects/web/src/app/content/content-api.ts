import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export type ContentPageKind = 'page' | 'guide';

/** A published page. The body arrives as HTML the API has already sanitized. */
export interface ContentPage {
  slug: string;
  locale: string;
  kind: ContentPageKind;
  title: string;
  bodyHtml: string;
  seoTitle: string | null;
  seoDescription: string | null;
  publishedAtUtc: string | null;
  updatedAtUtc: string;
}

export interface GuideSummary {
  slug: string;
  title: string;
  seoDescription: string | null;
  publishedAtUtc: string | null;
}

@Injectable({ providedIn: 'root' })
export class ContentApi {
  private readonly http = inject(HttpClient);

  page(slug: string): Promise<ContentPage> {
    return firstValueFrom(this.http.get<ContentPage>(`/api/v1/content/${slug}`));
  }

  guides(): Promise<GuideSummary[]> {
    return firstValueFrom(this.http.get<GuideSummary[]>('/api/v1/guides'));
  }
}
