import {
  ApplicationConfig,
  ErrorHandler,
  inject,
  isDevMode,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
} from '@angular/core';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideClientHydration } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { TranslocoService, provideTransloco } from '@jsverse/transloco';
import * as Sentry from '@sentry/angular';
import { firstValueFrom } from 'rxjs';

import { apiBaseInterceptor } from './core/api-base.interceptor';
import { environment } from '../environments/environment';
import { routes } from './app.routes';
import { DEFAULT_LOCALE, SUPPORTED_LOCALES } from './locales';
import { TranslationLoader } from './transloco-loader';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),
    {
      provide: ErrorHandler,
      useFactory: () => (environment.sentryDsn ? Sentry.createErrorHandler() : new ErrorHandler()),
    },
    provideRouter(routes),
    provideHttpClient(withInterceptors([apiBaseInterceptor])),
    provideClientHydration(),
    provideTransloco({
      config: {
        availableLangs: [...SUPPORTED_LOCALES],
        defaultLang: DEFAULT_LOCALE,
        fallbackLang: DEFAULT_LOCALE,
        reRenderOnLangChange: true,
        prodMode: !isDevMode(),
      },
      loader: TranslationLoader,
    }),
    // Block bootstrap until the default language is loaded: server rendering
    // then always emits translated text, and templates may translate
    // synchronously.
    provideAppInitializer(() => {
      const transloco = inject(TranslocoService);
      return firstValueFrom(transloco.load(DEFAULT_LOCALE));
    }),
  ],
};
