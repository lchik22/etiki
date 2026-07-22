import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

const BASE = '/api/v1/driver';

export type BookingStatus =
  | 'pending_payment'
  | 'pending_confirmation'
  | 'confirmed'
  | 'declined'
  | 'expired'
  | 'abandoned'
  | 'cancelled_by_traveler'
  | 'cancelled_by_driver'
  | 'completed';

export interface DriverTripSummary {
  id: number;
  publicCode: string;
  status: BookingStatus;
  routeTitle: string;
  travelDate: string;
  pickupTime: string;
  pickupAtUtc: string;
  pickupText: string;
  dropoffText: string | null;
  vehicleClass: string;
  pax: number;
}

export interface DriverTripList {
  total: number;
  page: number;
  pageSize: number;
  items: DriverTripSummary[];
}

export interface DriverTripAddOn {
  name: string;
  priceTetri: number;
}

export interface DriverTripDetail extends DriverTripSummary {
  flightNumber: string | null;
  notes: string | null;
  contactName: string;
  contactEmail: string;
  contactPhone: string;
  addOns: DriverTripAddOn[];
  paymentMethod: 'online' | 'offline';
  collectedBy: 'platform' | 'driver';
  totalTetri: number;
}

export interface DriverConfirmedDate {
  bookingId: number;
  publicCode: string;
  date: string;
}

export interface DriverAvailability {
  from: string;
  to: string;
  blockedDates: string[];
  confirmedTrips: DriverConfirmedDate[];
}

export interface DriverProfile {
  displayName: string;
  bioEn: string | null;
  languages: string[];
  photo: string | null;
  status: 'applied' | 'vetting' | 'active' | 'suspended' | 'offboarded';
  email: string | null;
  phone: string | null;
}

export interface UpdateDriverProfile {
  displayName: string;
  bioEn: string | null;
  languages: string[];
}

export interface DriverEarning {
  bookingId: number;
  publicCode: string;
  routeTitle: string;
  travelDate: string;
  status: string;
  collectedBy: 'platform' | 'driver';
  commissionPct: number;
  grossTetri: number;
  commissionTetri: number;
  netTetri: number;
  payoutStatus: 'unassigned' | 'pending' | 'paid';
  payoutId: number | null;
  payoutPeriodFrom: string | null;
  payoutPeriodTo: string | null;
  payoutPaidAtUtc: string | null;
}

export interface DriverEarnings {
  total: number;
  page: number;
  pageSize: number;
  totalGrossTetri: number;
  totalCommissionTetri: number;
  totalNetTetri: number;
  unassignedNetTetri: number;
  pendingNetTetri: number;
  paidNetTetri: number;
  items: DriverEarning[];
}

@Injectable({ providedIn: 'root' })
export class DriverConsoleApi {
  private readonly http = inject(HttpClient);

  trips(scope: 'upcoming' | 'history', page = 1, pageSize = 20): Promise<DriverTripList> {
    return firstValueFrom(
      this.http.get<DriverTripList>(`${BASE}/trips`, {
        params: { scope, page, pageSize },
      }),
    );
  }

  trip(id: number): Promise<DriverTripDetail> {
    return firstValueFrom(this.http.get<DriverTripDetail>(`${BASE}/trips/${id}`));
  }

  availability(from: string, to: string): Promise<DriverAvailability> {
    return firstValueFrom(
      this.http.get<DriverAvailability>(`${BASE}/availability`, { params: { from, to } }),
    );
  }

  blockDate(date: string): Promise<void> {
    return firstValueFrom(this.http.put<void>(`${BASE}/availability/${date}`, null));
  }

  unblockDate(date: string): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`${BASE}/availability/${date}`));
  }

  profile(): Promise<DriverProfile> {
    return firstValueFrom(this.http.get<DriverProfile>(`${BASE}/profile`));
  }

  updateProfile(profile: UpdateDriverProfile): Promise<DriverProfile> {
    return firstValueFrom(this.http.put<DriverProfile>(`${BASE}/profile`, profile));
  }

  earnings(page = 1, pageSize = 20): Promise<DriverEarnings> {
    return firstValueFrom(
      this.http.get<DriverEarnings>(`${BASE}/earnings`, { params: { page, pageSize } }),
    );
  }
}
