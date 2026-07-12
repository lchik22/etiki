import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  ApplicationConfig,
  ErrorHandler,
  inject,
  isDevMode,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
} from '@angular/core';
import { provideRouter } from '@angular/router';
import { TranslocoService, provideTransloco } from '@jsverse/transloco';
import * as Sentry from '@sentry/angular';
import { firstValueFrom } from 'rxjs';

import { environment } from '../environments/environment';
import { routes } from './app.routes';
import { authInterceptor } from './core/auth-interceptor';
import { TranslationLoader } from './transloco-loader';

// The console defaults to Georgian: drivers are its primary daily users.
// English is available for admin use and as the fallback for missing keys.
const DEFAULT_LANG = 'ka';
const AVAILABLE_LANGS = ['ka', 'en'];

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    {
      provide: ErrorHandler,
      useFactory: () =>
        environment.sentryDsn ? Sentry.createErrorHandler() : new ErrorHandler(),
    },
    provideRouter(routes),
    provideHttpClient(withInterceptors([authInterceptor])),
    provideTransloco({
      config: {
        availableLangs: AVAILABLE_LANGS,
        defaultLang: DEFAULT_LANG,
        fallbackLang: 'en',
        reRenderOnLangChange: true,
        prodMode: !isDevMode(),
      },
      loader: TranslationLoader,
    }),
    // Block bootstrap until the default language is loaded so templates may
    // translate synchronously.
    provideAppInitializer(() => {
      const transloco = inject(TranslocoService);
      return firstValueFrom(transloco.load(DEFAULT_LANG));
    }),
  ],
};
