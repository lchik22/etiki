import { Component, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { AuthService } from '../../core/auth';

type VerifyState = 'verifying' | 'success' | 'error';

@Component({
  selector: 'app-verify-email',
  imports: [RouterLink, TranslocoPipe],
  templateUrl: './verify-email.html',
})
export class VerifyEmailPage {
  private readonly auth = inject(AuthService);
  private readonly route = inject(ActivatedRoute);

  protected readonly state = signal<VerifyState>('verifying');

  constructor() {
    void this.verify();
  }

  private async verify(): Promise<void> {
    const params = this.route.snapshot.queryParamMap;
    const uid = Number(params.get('uid'));
    const token = params.get('token');
    if (!Number.isInteger(uid) || uid <= 0 || !token) {
      this.state.set('error');
      return;
    }

    try {
      await this.auth.verifyEmail(uid, token);
      this.state.set('success');
    } catch {
      this.state.set('error');
    }
  }
}
