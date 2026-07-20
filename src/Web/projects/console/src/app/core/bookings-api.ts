import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import {
  AdminBookingDetail,
  AdminBookingList,
  AdminBookingStatus,
  AdminRefundOverview,
  CreateManualBooking,
} from './api-types';

const BASE = '/api/v1/admin/bookings';

export interface BookingListFilters {
  status?: AdminBookingStatus;
  dateFrom?: string;
  dateTo?: string;
  page?: number;
  pageSize?: number;
}

@Injectable({ providedIn: 'root' })
export class BookingsApi {
  private readonly http = inject(HttpClient);

  list(filters: BookingListFilters = {}): Promise<AdminBookingList> {
    const params: Record<string, string | number> = {};
    if (filters.status) params['status'] = filters.status;
    if (filters.dateFrom) params['dateFrom'] = filters.dateFrom;
    if (filters.dateTo) params['dateTo'] = filters.dateTo;
    if (filters.page) params['page'] = filters.page;
    if (filters.pageSize) params['pageSize'] = filters.pageSize;
    return firstValueFrom(this.http.get<AdminBookingList>(BASE, { params }));
  }

  get(id: number): Promise<AdminBookingDetail> {
    return firstValueFrom(this.http.get<AdminBookingDetail>(`${BASE}/${id}`));
  }

  create(booking: CreateManualBooking): Promise<AdminBookingDetail> {
    return firstValueFrom(this.http.post<AdminBookingDetail>(BASE, booking));
  }

  reassign(id: number, driverId: number): Promise<AdminBookingDetail> {
    return firstValueFrom(
      this.http.post<AdminBookingDetail>(`${BASE}/${id}/reassign`, { driverId }),
    );
  }

  cancel(
    id: number,
    request: {
      cause: 'traveler' | 'driver';
      reason: string;
      refundOverrideTetri: number | null;
    },
  ): Promise<{ refundTetri: number; booking: AdminBookingDetail }> {
    return firstValueFrom(
      this.http.post<{ refundTetri: number; booking: AdminBookingDetail }>(
        `${BASE}/${id}/cancel`,
        request,
      ),
    );
  }

  refunds(id: number): Promise<AdminRefundOverview> {
    return firstValueFrom(this.http.get<AdminRefundOverview>(`${BASE}/${id}/refunds`));
  }

  refund(id: number, amountTetri: number, reason: string): Promise<AdminRefundOverview> {
    return firstValueFrom(
      this.http.post<AdminRefundOverview>(`${BASE}/${id}/refunds`, { amountTetri, reason }),
    );
  }
}
