import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface TravelerErasureResult {
  id: number;
  accountCount: number;
  bookingCount: number;
  reviewCount: number;
  customTripRequestCount: number;
  consentRecordCount: number;
  emailLogCount: number;
  atUtc: string;
}

@Injectable({ providedIn: 'root' })
export class ComplianceApi {
  private readonly http = inject(HttpClient);

  eraseTraveler(email: string): Promise<TravelerErasureResult> {
    return firstValueFrom(
      this.http.post<TravelerErasureResult>('/api/v1/admin/compliance/traveler-erasures', {
        email,
      }),
    );
  }
}
