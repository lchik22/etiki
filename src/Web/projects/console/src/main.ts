import { bootstrapApplication } from '@angular/platform-browser';
import * as Sentry from '@sentry/angular';

import { appConfig } from './app/app.config';
import { App } from './app/app';
import { environment } from './environments/environment';

// Error monitoring is enabled only when a DSN is configured, so local
// development works without an account.
if (environment.sentryDsn) {
  Sentry.init({
    dsn: environment.sentryDsn,
    release: environment.sentryRelease || undefined,
    environment: environment.production ? 'production' : 'development',
  });
}

bootstrapApplication(App, appConfig).catch((err) => console.error(err));
