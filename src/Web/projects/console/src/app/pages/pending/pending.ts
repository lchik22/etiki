import { Component, inject, signal } from '@angular/core';
import { Router } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { AuthService } from '../../core/auth';

@Component({
  selector: 'app-pending',
  imports: [TranslocoPipe],
  templateUrl: './pending.html',
})
export class PendingPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);

  protected readonly checking = signal(false);

  protected readonly email = this.auth.user()?.email ?? '';

  /**
   * Re-reads the session so a driver whose account an admin has just linked
   * lands in the workspace without signing out and back in.
   */
  protected async recheck(): Promise<void> {
    if (this.checking()) {
      return;
    }

    this.checking.set(true);
    try {
      await this.auth.refresh();
      await this.router.navigateByUrl(this.auth.homeUrl());
    } finally {
      this.checking.set(false);
    }
  }

  protected async signOut(): Promise<void> {
    await this.auth.logOut();
    await this.router.navigateByUrl('/login');
  }
}
