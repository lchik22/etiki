import { HttpClient } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface AuthUser {
  id: number;
  email: string;
  roles: string[];
}

interface AuthResponse {
  accessToken: string;
  expiresAtUtc: string;
  user: AuthUser;
}

/**
 * Session state for the console. The access token lives only in this service's
 * memory — it is never written to storage, so a page reload drops it and the
 * session is restored through the httpOnly refresh cookie instead.
 */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);

  private readonly userState = signal<AuthUser | null>(null);
  readonly user = this.userState.asReadonly();
  readonly isAdmin = computed(() => this.userState()?.roles.includes('Admin') ?? false);
  readonly isDriver = computed(() => this.userState()?.roles.includes('Driver') ?? false);
  readonly homeUrl = computed(() => {
    if (this.isAdmin()) return '/';
    if (this.isDriver()) return '/driver/trips';
    // A signed-in account without a console role is a driver awaiting an admin
    // link; it has a holding page rather than any workspace.
    if (this.userState() !== null) return '/pending';
    return '/login';
  });

  private accessToken: string | null = null;
  private refreshInFlight: Promise<boolean> | null = null;
  private sessionRestore: Promise<boolean> | null = null;

  get token(): string | null {
    return this.accessToken;
  }

  async logIn(email: string, password: string, turnstileToken: string): Promise<void> {
    const response = await firstValueFrom(
      this.http.post<AuthResponse>('/api/v1/auth/login', { email, password, turnstileToken }),
    );
    this.apply(response);
  }

  register(
    email: string,
    password: string,
    acceptedTermsAndPrivacy: boolean,
    turnstileToken: string,
  ): Promise<void> {
    return firstValueFrom(
      this.http.post<void>('/api/v1/auth/register', {
        email,
        password,
        acceptedTermsAndPrivacy,
        turnstileToken,
      }),
    );
  }

  verifyEmail(userId: number, token: string): Promise<void> {
    return firstValueFrom(this.http.post<void>('/api/v1/auth/verify-email', { userId, token }));
  }

  resendVerification(email: string, turnstileToken: string): Promise<void> {
    return firstValueFrom(
      this.http.post<void>('/api/v1/auth/resend-verification', { email, turnstileToken }),
    );
  }

  async logOut(): Promise<void> {
    try {
      await firstValueFrom(this.http.post<void>('/api/v1/auth/logout', {}));
    } finally {
      this.clear();
    }
  }

  /**
   * One refresh-cookie exchange per app load, awaited by the route guards, so a
   * reload lands back in the workspace without re-entering credentials.
   */
  ensureSession(): Promise<boolean> {
    this.sessionRestore ??= this.refresh();
    return this.sessionRestore;
  }

  /** Rotates the refresh cookie into a fresh access token; concurrent calls share one request. */
  refresh(): Promise<boolean> {
    this.refreshInFlight ??= this.doRefresh().finally(() => (this.refreshInFlight = null));
    return this.refreshInFlight;
  }

  private async doRefresh(): Promise<boolean> {
    try {
      const response = await firstValueFrom(
        this.http.post<AuthResponse>('/api/v1/auth/refresh', {}),
      );
      this.apply(response);
      return true;
    } catch {
      this.clear();
      return false;
    }
  }

  private apply(response: AuthResponse): void {
    this.accessToken = response.accessToken;
    this.userState.set(response.user);
  }

  private clear(): void {
    this.accessToken = null;
    this.userState.set(null);
  }
}
