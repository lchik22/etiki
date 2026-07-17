import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import { AdminContentPage, AdminContentPageSummary, SaveContentPage } from './api-types';

const BASE = '/api/v1/admin/content';

@Injectable({ providedIn: 'root' })
export class ContentApi {
  private readonly http = inject(HttpClient);

  listPages(): Promise<AdminContentPageSummary[]> {
    return firstValueFrom(this.http.get<AdminContentPageSummary[]>(`${BASE}/pages`));
  }

  getPage(id: number): Promise<AdminContentPage> {
    return firstValueFrom(this.http.get<AdminContentPage>(`${BASE}/pages/${id}`));
  }

  createPage(request: SaveContentPage): Promise<AdminContentPage> {
    return firstValueFrom(this.http.post<AdminContentPage>(`${BASE}/pages`, request));
  }

  updatePage(id: number, request: SaveContentPage): Promise<AdminContentPage> {
    return firstValueFrom(this.http.put<AdminContentPage>(`${BASE}/pages/${id}`, request));
  }

  publishPage(id: number): Promise<AdminContentPage> {
    return firstValueFrom(this.http.post<AdminContentPage>(`${BASE}/pages/${id}/publish`, null));
  }

  unpublishPage(id: number): Promise<AdminContentPage> {
    return firstValueFrom(this.http.post<AdminContentPage>(`${BASE}/pages/${id}/unpublish`, null));
  }

  deletePage(id: number): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`${BASE}/pages/${id}`));
  }

  /**
   * Renders unsaved markdown through the same path the public page uses, so the
   * preview cannot show something the published page would not.
   */
  preview(bodyMarkdown: string): Promise<{ bodyHtml: string }> {
    return firstValueFrom(
      this.http.post<{ bodyHtml: string }>(`${BASE}/preview`, { bodyMarkdown }),
    );
  }
}
