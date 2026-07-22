import { Component, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AuthService } from '../../core/auth';

@Component({
  selector: 'app-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, TranslocoPipe],
  templateUrl: './shell.html',
})
export class ShellPage {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  protected readonly transloco = inject(TranslocoService);

  protected readonly sections = [
    'bookings',
    'places',
    'routes',
    'addons',
    'prices',
    'drivers',
    'payouts',
    'reviews',
    'content',
    'audit',
    'privacy',
  ];

  protected switchLanguage(): void {
    this.transloco.setActiveLang(this.transloco.getActiveLang() === 'ka' ? 'en' : 'ka');
  }

  protected async logOut(): Promise<void> {
    await this.auth.logOut();
    await this.router.navigateByUrl('/login');
  }
}
