import { Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { AuthService } from '../../core/auth';

@Component({
  selector: 'app-shell',
  imports: [TranslocoPipe],
  templateUrl: './shell.html',
})
export class ShellPage {
  protected readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected async logOut(): Promise<void> {
    await this.auth.logOut();
    await this.router.navigateByUrl('/login');
  }
}
