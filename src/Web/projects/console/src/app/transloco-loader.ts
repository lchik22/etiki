import { Injectable } from '@angular/core';
import { Translation, TranslocoLoader } from '@jsverse/transloco';

/**
 * Loads translations via dynamic import so they ship with the build output
 * instead of being fetched over HTTP at runtime.
 */
@Injectable({ providedIn: 'root' })
export class TranslationLoader implements TranslocoLoader {
  getTranslation(lang: string): Promise<Translation> {
    return import(`../i18n/${lang}.json`).then((m) => m.default);
  }
}
