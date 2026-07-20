import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export type PayoutStatus = 'pending' | 'paid';

export interface PayoutItem {
  id: number;
  bookingId: number;
  publicCode: string;
  routeTitle: string;
  travelDate: string;
  bookingStatus: 'completed' | 'cancelled_by_traveler';
  collectedBy: 'platform' | 'driver';
  commissionPct: number;
  grossTetri: number;
  commissionTetri: number;
  netTetri: number;
}

export interface Payout {
  id: number;
  driverId: number;
  driverName: string;
  periodFrom: string;
  periodTo: string;
  totalTetri: number;
  status: PayoutStatus;
  bankReference: string | null;
  paidAtUtc: string | null;
  items: PayoutItem[];
}

export interface PayoutList {
  total: number;
  page: number;
  pageSize: number;
  items: Payout[];
}

export interface PayoutSettlement {
  id: number;
  status: 'paid';
  bankReference: string;
  paidAtUtc: string;
}

@Injectable({ providedIn: 'root' })
export class PayoutApi {
  private readonly http = inject(HttpClient);

  list(status: 'all' | PayoutStatus, page = 1, pageSize = 20): Promise<PayoutList> {
    const params = new HttpParams()
      .set('status', status)
      .set('page', page)
      .set('pageSize', pageSize);
    return firstValueFrom(this.http.get<PayoutList>('/api/v1/admin/payouts', { params }));
  }

  markPaid(id: number, bankReference: string): Promise<PayoutSettlement> {
    return firstValueFrom(
      this.http.post<PayoutSettlement>(`/api/v1/admin/payouts/${id}/mark-paid`, {
        bankReference,
      }),
    );
  }
}
