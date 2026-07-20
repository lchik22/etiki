import { HttpErrorResponse } from '@angular/common/http';
import { ChangeDetectionStrategy, Component, afterNextRender, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe } from '@jsverse/transloco';

import { ManageBookingApi, ManageBookingView } from '../../booking/manage-booking-api';
import { DisplayCurrency } from '../../core/display-currency';
import { DEFAULT_LOCALE } from '../../locales';
import { SeoService } from '../../seo.service';
import { CurrencySelector } from '../../shared/currency-selector/currency-selector';

type PageState = 'loading' | 'ready' | 'invalid' | 'error';

const STATUS_KEYS: Readonly<Record<string, string>> = {
  pending_payment: 'manageBooking.status.pendingPayment',
  pending_confirmation: 'manageBooking.status.pendingConfirmation',
  confirmed: 'manageBooking.status.confirmed',
  declined: 'manageBooking.status.declined',
  expired: 'manageBooking.status.expired',
  abandoned: 'manageBooking.status.abandoned',
  cancelled_by_traveler: 'manageBooking.status.cancelledByTraveler',
  cancelled_by_driver: 'manageBooking.status.cancelledByDriver',
  completed: 'manageBooking.status.completed',
};

@Component({
  selector: 'app-manage-booking',
  imports: [RouterLink, TranslocoPipe, CurrencySelector],
  templateUrl: './manage-booking.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ManageBookingPage {
  protected readonly homePath = `/${DEFAULT_LOCALE}`;
  protected readonly state = signal<PageState>('loading');
  protected readonly booking = signal<ManageBookingView | null>(null);
  protected readonly confirmingCancel = signal(false);
  protected readonly cancelling = signal(false);
  protected readonly cancelFailed = signal(false);
  protected readonly cancelled = signal(false);
  protected readonly currency = inject(DisplayCurrency);

  private readonly route = inject(ActivatedRoute);
  private readonly api = inject(ManageBookingApi);

  constructor() {
    inject(SeoService).apply({
      titleKey: 'manageBooking.metaTitle',
      descriptionKey: 'manageBooking.metaDescription',
      path: 'bookings/manage',
      robots: 'noindex,nofollow',
    });

    // The credential lives in the fragment so it never reaches the SSR server.
    // Read it only after browser rendering, then send it to the API in a body.
    afterNextRender(() => {
      void this.load();
    });
  }

  protected statusKey(status: string): string {
    return STATUS_KEYS[status] ?? 'manageBooking.status.unknown';
  }

  protected requestCancellation(): void {
    this.cancelFailed.set(false);
    this.confirmingCancel.set(true);
  }

  protected keepBooking(): void {
    this.confirmingCancel.set(false);
    this.cancelFailed.set(false);
  }

  protected async cancelBooking(): Promise<void> {
    const current = this.booking();
    if (!current?.canCancel || !current.cancelToken || this.cancelling()) {
      return;
    }

    this.cancelling.set(true);
    this.cancelFailed.set(false);
    try {
      const result = await this.api.cancel(current.cancelToken);
      this.booking.set({
        ...current,
        status: result.status,
        canCancel: false,
        cancellationRefundTetri: result.refundTetri,
        cancelToken: null,
      });
      this.confirmingCancel.set(false);
      this.cancelled.set(true);
    } catch {
      this.cancelFailed.set(true);
    } finally {
      this.cancelling.set(false);
    }
  }

  private async load(): Promise<void> {
    const token = new URLSearchParams(this.route.snapshot.fragment ?? '').get('token');
    if (!token) {
      this.state.set('invalid');
      return;
    }

    try {
      this.booking.set(await this.api.view(token));
      this.state.set('ready');
    } catch (error) {
      const status = error instanceof HttpErrorResponse ? error.status : 0;
      this.state.set(status === 400 || status === 404 ? 'invalid' : 'error');
    }
  }
}
