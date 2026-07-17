import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { SaveContentPage } from './api-types';
import { ContentApi } from './content-api';

describe('ContentApi', () => {
  function setup(): { api: ContentApi; http: HttpTestingController } {
    TestBed.configureTestingModule({
      providers: [ContentApi, provideHttpClient(), provideHttpClientTesting()],
    });
    return {
      api: TestBed.inject(ContentApi),
      http: TestBed.inject(HttpTestingController),
    };
  }

  const page: SaveContentPage = {
    slug: 'insurance-2026',
    locale: 'en',
    kind: 'page',
    title: 'Insurance requirements',
    bodyMarkdown: 'Coverage must be at least **30 000 GEL**.',
    seoTitle: null,
    seoDescription: 'What tourists must carry from January 2026.',
  };

  it('creates a page from the authored fields', async () => {
    const { api, http } = setup();

    const result = api.createPage(page);
    const request = http.expectOne('/api/v1/admin/content/pages');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual(page);
    request.flush({ id: 3, ...page, status: 'draft', publishedAtUtc: null });

    await expect(result).resolves.toMatchObject({ id: 3, status: 'draft' });
  });

  it('publishes and unpublishes a page', async () => {
    const { api, http } = setup();

    const published = api.publishPage(3);
    const publish = http.expectOne('/api/v1/admin/content/pages/3/publish');
    expect(publish.request.method).toBe('POST');
    publish.flush({ id: 3, status: 'published' });
    await expect(published).resolves.toMatchObject({ status: 'published' });

    const withdrawn = api.unpublishPage(3);
    const unpublish = http.expectOne('/api/v1/admin/content/pages/3/unpublish');
    expect(unpublish.request.method).toBe('POST');
    unpublish.flush({ id: 3, status: 'draft' });
    await expect(withdrawn).resolves.toMatchObject({ status: 'draft' });
  });

  it('renders the preview through the server rather than in the browser', async () => {
    const { api, http } = setup();

    const result = api.preview('**bold**');
    const request = http.expectOne('/api/v1/admin/content/preview');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ bodyMarkdown: '**bold**' });
    request.flush({ bodyHtml: '<p><strong>bold</strong></p>' });

    await expect(result).resolves.toEqual({ bodyHtml: '<p><strong>bold</strong></p>' });
  });
});
