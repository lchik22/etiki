import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AdminContentPageSummary } from '../../core/api-types';
import { ContentApi } from '../../core/content-api';
import { problemMessage } from '../../core/format';

@Component({
  selector: 'app-content',
  imports: [RouterLink, TranslocoPipe],
  templateUrl: './content.html',
})
export class ContentPage {
  private readonly api = inject(ContentApi);
  private readonly transloco = inject(TranslocoService);

  protected readonly pages = signal<AdminContentPageSummary[]>([]);
  protected readonly loading = signal(true);
  protected readonly error = signal<string | null>(null);
  protected readonly working = signal<number | null>(null);

  protected readonly guides = computed(() =>
    this.pages().filter((page) => page.kind === 'guide'),
  );
  protected readonly staticPages = computed(() =>
    this.pages().filter((page) => page.kind === 'page'),
  );

  constructor() {
    void this.load();
  }

  protected async togglePublished(page: AdminContentPageSummary): Promise<void> {
    if (this.working() !== null) return;
    this.working.set(page.id);
    this.error.set(null);
    try {
      if (page.status === 'published') {
        await this.api.unpublishPage(page.id);
      } else {
        await this.api.publishPage(page.id);
      }
      await this.load();
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.working.set(null);
    }
  }

  protected async remove(page: AdminContentPageSummary): Promise<void> {
    if (!confirm(this.transloco.translate('common.confirmDelete', { name: page.title }))) {
      return;
    }

    this.error.set(null);
    try {
      await this.api.deletePage(page.id);
      await this.load();
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    }
  }

  private async load(): Promise<void> {
    this.loading.set(true);
    try {
      this.pages.set(await this.api.listPages());
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.loading.set(false);
    }
  }
}
