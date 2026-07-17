import { mergeApplicationConfig, ApplicationConfig } from '@angular/core';
import { provideServerRendering, withRoutes } from '@angular/ssr';
import { appConfig } from './app.config';
import { serverRoutes } from './app.routes.server';
import { API_BASE_URL } from './core/api-base.interceptor';

const serverConfig: ApplicationConfig = {
  providers: [
    provideServerRendering(withRoutes(serverRoutes)),
    // Relative `/api` calls made during rendering are rewritten to this origin;
    // the render server reaches the API over the internal network.
    { provide: API_BASE_URL, useValue: process.env['API_BASE_URL'] ?? 'http://localhost:5080' },
  ],
};

export const config = mergeApplicationConfig(appConfig, serverConfig);
