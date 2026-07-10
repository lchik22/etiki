import { Component, inject } from '@angular/core';
import { Router } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { FakeAuth } from '../../fake-auth';

@Component({
  selector: 'app-shell',
  imports: [TranslocoPipe],
  templateUrl: './shell.html',
})
export class ShellPage {
  private readonly auth = inject(FakeAuth);
  private readonly router = inject(Router);

  logOut(): void {
    this.auth.logOut();
    void this.router.navigateByUrl('/login');
  }
}
