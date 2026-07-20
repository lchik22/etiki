import { DatePipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AdminBookingDetail, AdminRefundOverview } from '../../core/api-types';
import { BookingsApi } from '../../core/bookings-api';
import {
  formatGel,
  formatLocalDate,
  formatLocalTime,
  parseGelToTetri,
  problemMessage,
} from '../../core/format';

@Component({
  selector: 'app-booking-detail',
  imports: [DatePipe, FormsModule, RouterLink, TranslocoPipe],
  templateUrl: './booking-detail.html',
})
export class BookingDetailPage {
  private readonly api = inject(BookingsApi);
  private readonly route = inject(ActivatedRoute);
  private readonly transloco = inject(TranslocoService);
  private readonly bookingId = Number(this.route.snapshot.paramMap.get('id'));

  protected readonly booking = signal<AdminBookingDetail | null>(null);
  protected readonly refunds = signal<AdminRefundOverview | null>(null);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly success = signal<string | null>(null);
  protected readonly showCancellation = signal(false);
  protected readonly showManualRefund = signal(false);
  protected reassignDriverId = '';
  protected cancelCause: 'traveler' | 'driver' = 'traveler';
  protected cancellationReason = '';
  protected refundOverrideGel = '';
  protected manualRefundGel = '';
  protected manualRefundReason = '';

  protected readonly formatGel = formatGel;
  protected readonly formatLocalTime = formatLocalTime;

  constructor() {
    void this.load();
  }

  protected formatDate(value: string): string {
    return formatLocalDate(value, this.transloco.getActiveLang());
  }

  protected actorLabel(type: string, name: string | null): string {
    return name ?? this.transloco.translate(`bookings.actor.${type}`);
  }

  protected async reassign(): Promise<void> {
    const driverId = Number(this.reassignDriverId);
    if (!Number.isInteger(driverId) || driverId <= 0 || this.saving()) return;
    this.saving.set(true);
    this.clearMessages();
    try {
      this.booking.set(await this.api.reassign(this.bookingId, driverId));
      this.reassignDriverId = '';
      this.success.set(this.transloco.translate('bookings.reassignSuccess'));
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.saving.set(false);
    }
  }

  protected async cancelBooking(): Promise<void> {
    const reason = this.cancellationReason.trim();
    if (!reason || this.saving()) return;

    let refundOverrideTetri: number | null = null;
    if (this.cancelCause === 'traveler' && this.refundOverrideGel.trim()) {
      refundOverrideTetri = parseGelToTetri(this.refundOverrideGel);
      if (refundOverrideTetri === null) {
        this.error.set(this.transloco.translate('bookings.invalidRefund'));
        return;
      }
    }

    this.saving.set(true);
    this.clearMessages();
    try {
      const result = await this.api.cancel(this.bookingId, {
        cause: this.cancelCause,
        reason,
        refundOverrideTetri,
      });
      this.booking.set(result.booking);
      this.showCancellation.set(false);
      this.success.set(
        this.transloco.translate('bookings.cancelSuccess', {
          amount: formatGel(result.refundTetri),
        }),
      );
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.saving.set(false);
    }
  }

  protected async createRefund(): Promise<void> {
    const amountTetri = parseGelToTetri(this.manualRefundGel);
    const reason = this.manualRefundReason.trim();
    if (amountTetri === null || amountTetri <= 0) {
      this.error.set(this.transloco.translate('bookings.invalidRefund'));
      return;
    }
    if (!reason || this.saving()) return;

    this.saving.set(true);
    this.clearMessages();
    try {
      this.refunds.set(await this.api.refund(this.bookingId, amountTetri, reason));
      this.showManualRefund.set(false);
      this.manualRefundGel = '';
      this.manualRefundReason = '';
      this.success.set(
        this.transloco.translate('bookings.manualRefundSuccess', {
          amount: formatGel(amountTetri),
        }),
      );
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.saving.set(false);
    }
  }

  private async load(): Promise<void> {
    try {
      const booking = await this.api.get(this.bookingId);
      this.booking.set(booking);
      if (booking.paymentMethod === 'online') {
        this.refunds.set(await this.api.refunds(this.bookingId));
      }
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('bookings.notFound'));
    } finally {
      this.loading.set(false);
    }
  }

  private clearMessages(): void {
    this.error.set(null);
    this.success.set(null);
  }
}
