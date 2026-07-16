import { Component, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AuthService } from '../../core/auth';
import { TelegramApi } from '../../core/telegram-api';

@Component({
  selector: 'app-driver-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, TranslocoPipe],
  templateUrl: './driver-shell.html',
})
export class DriverShellPage {
  protected readonly auth = inject(AuthService);
  protected readonly transloco = inject(TranslocoService);
  protected readonly telegram = inject(TelegramApi);
  private readonly router = inject(Router);

  constructor() {
    // Status failures stay silent here: the shell must render even when the
    // status probe fails, and the link page reports its own errors.
    void this.telegram.refreshStatus().catch(() => undefined);
  }

  protected switchLanguage(): void {
    this.transloco.setActiveLang(this.transloco.getActiveLang() === 'ka' ? 'en' : 'ka');
  }

  protected async logOut(): Promise<void> {
    await this.auth.logOut();
    await this.router.navigateByUrl('/login');
  }
}
