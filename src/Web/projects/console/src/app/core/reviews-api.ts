import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export type ReviewStatus = 'pending' | 'approved' | 'rejected';

export interface AdminReview {
  id: number;
  bookingCode: string;
  driverName: string;
  routeTitle: string;
  rating: number;
  text: string;
  status: ReviewStatus;
  rejectionReason: string | null;
  submittedAtUtc: string;
  moderatedAtUtc: string | null;
}

@Injectable({ providedIn: 'root' })
export class ReviewsApi {
  private readonly http = inject(HttpClient);

  list(status: ReviewStatus | 'all' = 'pending'): Promise<AdminReview[]> {
    const params = new HttpParams().set('status', status);
    return firstValueFrom(this.http.get<AdminReview[]>('/api/v1/admin/reviews', { params }));
  }

  approve(id: number): Promise<void> {
    return firstValueFrom(this.http.post<void>(`/api/v1/admin/reviews/${id}/approve`, null));
  }

  reject(id: number, reason: string): Promise<void> {
    return firstValueFrom(this.http.post<void>(`/api/v1/admin/reviews/${id}/reject`, { reason }));
  }
}
