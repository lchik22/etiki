import { Component, inject } from '@angular/core';
import { Router, RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AuthService } from '../../core/auth';

@Component({
  selector: 'app-driver-shell',
  imports: [RouterOutlet, RouterLink, RouterLinkActive, TranslocoPipe],
  templateUrl: './driver-shell.html',
})
export class DriverShellPage {
  protected readonly auth = inject(AuthService);
  protected readonly transloco = inject(TranslocoService);
  private readonly router = inject(Router);

  protected switchLanguage(): void {
    this.transloco.setActiveLang(this.transloco.getActiveLang() === 'ka' ? 'en' : 'ka');
  }

  protected async logOut(): Promise<void> {
    await this.auth.logOut();
    await this.router.navigateByUrl('/login');
  }
}
