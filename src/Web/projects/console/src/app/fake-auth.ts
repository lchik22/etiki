import { Injectable, inject, signal } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';

const STORAGE_KEY = 'etiki-console-fake-session';

/**
 * Placeholder gate: accepts any credentials and remembers the "session" for
 * the tab lifetime. It authenticates nothing and protects nothing — it exists
 * so the console shell and its routing have their final shape before the real
 * identity work replaces it wholesale.
 */
@Injectable({ providedIn: 'root' })
export class FakeAuth {
  private readonly loggedInState = signal(sessionStorage.getItem(STORAGE_KEY) !== null);
  readonly loggedIn = this.loggedInState.asReadonly();

  logIn(): void {
    sessionStorage.setItem(STORAGE_KEY, '1');
    this.loggedInState.set(true);
  }

  logOut(): void {
    sessionStorage.removeItem(STORAGE_KEY);
    this.loggedInState.set(false);
  }
}

export const fakeAuthGuard: CanActivateFn = () =>
  inject(FakeAuth).loggedIn() || inject(Router).createUrlTree(['/login']);
