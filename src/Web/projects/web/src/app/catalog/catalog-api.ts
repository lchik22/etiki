import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export type RouteType = 'transfer' | 'day_trip';

export interface RouteSummary {
  slug: string;
  titleEn: string;
  summaryEn: string;
  type: RouteType;
  durationHours: number;
  activeMonthFrom: number | null;
  activeMonthTo: number | null;
  departurePlaceNameEn: string;
  priceFromTetri: number | null;
  priceFromGel: string | null;
}

export interface Place {
  slug: string;
  nameEn: string;
  region: string;
  lat: number | null;
  lng: number | null;
  tags: string[];
  openMonthFrom: number | null;
  openMonthTo: number | null;
  hoursNote: string | null;
  fourWdRequired: boolean;
  descriptionEn: string | null;
  photos: string[];
}

export interface RouteStop {
  order: number;
  stayMinutes: number;
  noteEn: string | null;
  place: Place;
}

export interface RoutePrice {
  vehicleClassCode: string;
  vehicleClassNameEn: string;
  minPax: number;
  maxPax: number;
  priceTetri: number;
  priceGel: string;
}

export interface PublicReview {
  rating: number;
  text: string;
  submittedAtUtc: string;
}

export interface ReviewSummary {
  reviewCount: number;
  averageRating: number | null;
}

export interface RouteDetail {
  slug: string;
  titleEn: string;
  summaryEn: string;
  type: RouteType;
  durationHours: number;
  activeMonthFrom: number | null;
  activeMonthTo: number | null;
  departurePlace: Place;
  stops: RouteStop[];
  prices: RoutePrice[];
  reviewSummary: ReviewSummary;
  reviews: PublicReview[];
}

export interface PublicVehicle {
  vehicleClassCode: string;
  vehicleClassNameEn: string;
  make: string;
  model: string;
  year: number;
  seats: number;
  photos: string[];
}

export interface PublicDriver {
  id: number;
  displayName: string;
  bioEn: string | null;
  languages: string[];
  photo: string | null;
  vehicles: PublicVehicle[];
}

export interface PublicDriverDetail extends PublicDriver {
  reviewSummary: ReviewSummary;
  reviews: PublicReview[];
}

/** Read access to the published catalog for the public marketing pages. */
@Injectable({ providedIn: 'root' })
export class CatalogApi {
  private readonly http = inject(HttpClient);

  /** Published routes, optionally narrowed to a place-tag theme. */
  routes(tag?: string): Promise<RouteSummary[]> {
    const params = tag ? new HttpParams().set('tag', tag) : undefined;
    return firstValueFrom(this.http.get<RouteSummary[]>('/api/v1/routes', { params }));
  }

  route(slug: string): Promise<RouteDetail> {
    return firstValueFrom(this.http.get<RouteDetail>(`/api/v1/routes/${encodeURIComponent(slug)}`));
  }

  drivers(): Promise<PublicDriver[]> {
    return firstValueFrom(this.http.get<PublicDriver[]>('/api/v1/drivers'));
  }

  driver(id: number): Promise<PublicDriverDetail> {
    return firstValueFrom(this.http.get<PublicDriverDetail>(`/api/v1/drivers/${id}`));
  }
}
