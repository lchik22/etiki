import { afterNextRender, Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';

import { Analytics } from './core/analytics';
import { SeoService } from './seo.service';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  templateUrl: './app.html',
  styleUrl: './app.css',
})
export class App {
  constructor() {
    // Sitewide structured data lives with the shell, not any one page.
    inject(SeoService).setOrganizationJsonLd();
    const analytics = inject(Analytics);
    afterNextRender(() => analytics.init());
  }
}
