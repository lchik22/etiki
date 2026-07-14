import { Component, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { SeoService } from '../../seo.service';

@Component({
  selector: 'app-home',
  imports: [RouterLink, TranslocoPipe],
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
