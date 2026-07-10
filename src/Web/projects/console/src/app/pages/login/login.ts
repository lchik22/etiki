import { Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { FakeAuth } from '../../fake-auth';

@Component({
  selector: 'app-login',
  imports: [TranslocoPipe],
  templateUrl: './login.html',
})
export class LoginPage {
  private readonly auth = inject(FakeAuth);
  private readonly router = inject(Router);

  // Placeholder gate: any input passes, so the values are never read.
  logIn(event: Event): void {
    event.preventDefault();
    this.auth.logIn();
    void this.router.navigateByUrl('/');
  }
}
