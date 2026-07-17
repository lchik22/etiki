import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface CustomTripRequest {
  name: string;
  email: string;
  phone: string;
  description: string;
  dateFrom: string | null;
  dateTo: string | null;
  pax: number | null;
  budgetTetri: number | null;
  turnstileToken: string;
}

export interface DriverApplicationRequest {
  name: string;
  email: string;
  phone: string;
  city: string;
  vehicleDesc: string;
  languages: string;
  turnstileToken: string;
}

/**
 * The public lead-capture forms. Both are recorded and picked up by a human;
 * neither returns a resource the submitter can fetch.
 */
@Injectable({ providedIn: 'root' })
export class LeadsApi {
  private readonly http = inject(HttpClient);

  submitCustomTrip(request: CustomTripRequest): Promise<void> {
    return firstValueFrom(this.http.post<void>('/api/v1/custom-trip-requests', request));
  }

  submitDriverApplication(request: DriverApplicationRequest): Promise<void> {
    return firstValueFrom(this.http.post<void>('/api/v1/driver-applications', request));
  }
}
