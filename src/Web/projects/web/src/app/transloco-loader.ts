import { Injectable } from '@angular/core';
import { Translation, TranslocoLoader } from '@jsverse/transloco';

/**
 * Loads translations via dynamic import so they are part of the build output.
 * This works identically on the server and in the browser — no HTTP fetch,
 * which server-side rendering could not perform against a relative URL.
 */
@Injectable({ providedIn: 'root' })
export class TranslationLoader implements TranslocoLoader {
  getTranslation(lang: string): Promise<Translation> {
    return import(`../i18n/${lang}.json`).then((m) => m.default);
  }
}
