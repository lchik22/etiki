import { Component, inject } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import { SeoService } from '../../seo.service';

@Component({
  selector: 'app-home',
  imports: [TranslocoPipe],
  templateUrl: './home.html',
})
export class HomePage {
  constructor() {
    inject(SeoService).apply({
      titleKey: 'home.metaTitle',
      descriptionKey: 'home.metaDescription',
      path: '',
    });
  }
}
