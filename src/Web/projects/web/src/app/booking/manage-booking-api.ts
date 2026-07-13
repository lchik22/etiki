import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface ManageBookingAddOn {
  name: string;
  priceTetri: number;
}

export interface ManageBookingDriver {
  displayName: string;
  photo: string | null;
  phone: string | null;
  vehicleMake: string | null;
  vehicleModel: string | null;
  vehicleYear: number | null;
  vehiclePlate: string | null;
}

export interface ManageBookingView {
  publicCode: string;
  status: string;
  routeTitle: string;
  travelDate: string;
  pickupTime: string;
  pickupText: string;
  dropoffText: string | null;
  vehicleClassName: string;
  pax: number;
  addOns: ManageBookingAddOn[];
  totalTetri: number;
  driver: ManageBookingDriver | null;
  canCancel: boolean;
  cancellationRefundTetri: number | null;
  cancelToken: string | null;
}

export interface ManageBookingCancelResult {
  publicCode: string;
  status: string;
  refundTetri: number;
}

@Injectable({ providedIn: 'root' })
export class ManageBookingApi {
  private readonly http = inject(HttpClient);

  view(token: string): Promise<ManageBookingView> {
    return firstValueFrom(
      this.http.post<ManageBookingView>('/api/v1/bookings/manage/view', { token }),
    );
  }

  cancel(token: string): Promise<ManageBookingCancelResult> {
    return firstValueFrom(
      this.http.post<ManageBookingCancelResult>('/api/v1/bookings/manage/cancel', { token }),
    );
  }
}
