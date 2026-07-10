import { Component, RESPONSE_INIT, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { DEFAULT_LOCALE } from '../../locales';

@Component({
  selector: 'app-not-found',
  imports: [RouterLink, TranslocoPipe],
  templateUrl: './not-found.html',
})
export class NotFoundPage {
  protected readonly homePath = `/${DEFAULT_LOCALE}`;

  constructor() {
    // Only available during server rendering; makes the server answer 404
    // instead of a soft 200.
    const responseInit = inject(RESPONSE_INIT, { optional: true });
    if (responseInit) {
      responseInit.status = 404;
    }
  }
}
