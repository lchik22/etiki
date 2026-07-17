import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AdminContentPage, ContentPageKind } from '../../core/api-types';
import { ContentApi } from '../../core/content-api';
import { problemMessage } from '../../core/format';

@Component({
  selector: 'app-content-detail',
  imports: [ReactiveFormsModule, RouterLink, TranslocoPipe],
  templateUrl: './content-detail.html',
})
export class ContentDetailPage {
  private readonly api = inject(ContentApi);
  private readonly transloco = inject(TranslocoService);
  private readonly router = inject(Router);
  private readonly activatedRoute = inject(ActivatedRoute);

  protected readonly page = signal<AdminContentPage | null>(null);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly previewHtml = signal<string | null>(null);
  protected readonly previewing = signal(false);

  protected readonly form = inject(NonNullableFormBuilder).group({
    slug: ['', Validators.required],
    locale: ['en', Validators.required],
    kind: ['page' as ContentPageKind, Validators.required],
    title: ['', Validators.required],
    bodyMarkdown: ['', Validators.required],
    seoTitle: [''],
    seoDescription: [''],
  });

  constructor() {
    void this.load();
    // A stale preview beside edited markdown is worse than none: it shows the
    // author something the page would no longer render.
    this.form.controls.bodyMarkdown.valueChanges.subscribe(() => this.previewHtml.set(null));
  }

  protected async save(event: Event): Promise<void> {
    event.preventDefault();
    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    const request = {
      slug: value.slug.trim(),
      locale: value.locale,
      kind: value.kind,
      title: value.title.trim(),
      bodyMarkdown: value.bodyMarkdown,
      seoTitle: value.seoTitle.trim() || null,
      seoDescription: value.seoDescription.trim() || null,
    };

    this.saving.set(true);
    this.error.set(null);
    try {
      const existing = this.page();
      if (existing) {
        this.apply(await this.api.updatePage(existing.id, request));
      } else {
        const created = await this.api.createPage(request);
        await this.router.navigate(['/content', created.id]);
      }
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.saving.set(false);
    }
  }

  protected async preview(): Promise<void> {
    if (this.previewing()) return;
    this.previewing.set(true);
    this.error.set(null);
    try {
      const rendered = await this.api.preview(this.form.controls.bodyMarkdown.value);
      this.previewHtml.set(rendered.bodyHtml);
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.previewing.set(false);
    }
  }

  protected async togglePublished(): Promise<void> {
    const existing = this.page();
    if (!existing || this.saving()) return;
    this.saving.set(true);
    this.error.set(null);
    try {
      this.apply(
        existing.status === 'published'
          ? await this.api.unpublishPage(existing.id)
          : await this.api.publishPage(existing.id),
      );
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.saving.set(false);
    }
  }

  private apply(page: AdminContentPage): void {
    this.page.set(page);
    this.form.setValue({
      slug: page.slug,
      locale: page.locale,
      kind: page.kind,
      title: page.title,
      bodyMarkdown: page.bodyMarkdown,
      seoTitle: page.seoTitle ?? '',
      seoDescription: page.seoDescription ?? '',
    });
  }

  private async load(): Promise<void> {
    // The create route carries no id; anything else is an existing page.
    const id = this.activatedRoute.snapshot.paramMap.get('id');
    if (!id) {
      this.loading.set(false);
      return;
    }

    try {
      this.apply(await this.api.getPage(Number(id)));
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.loading.set(false);
    }
  }
}
