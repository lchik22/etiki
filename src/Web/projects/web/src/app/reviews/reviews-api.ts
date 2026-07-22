import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface SubmitReview {
  token: string;
  rating: number;
  text: string;
}

@Injectable({ providedIn: 'root' })
export class ReviewsApi {
  private readonly http = inject(HttpClient);

  submit(review: SubmitReview): Promise<void> {
    return firstValueFrom(this.http.post<void>('/api/v1/reviews', review));
  }
}
