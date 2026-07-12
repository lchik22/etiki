import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import {
  AdminAddOn,
  AdminPlace,
  AdminRouteDetail,
  AdminRouteSummary,
  PriceMatrix,
  SaveAddOn,
  SavePlace,
  SaveRoute,
  VehicleClass,
} from './api-types';

const BASE = '/api/v1/admin/catalog';

@Injectable({ providedIn: 'root' })
export class CatalogApi {
  private readonly http = inject(HttpClient);

  listPlaces(): Promise<AdminPlace[]> {
    return firstValueFrom(this.http.get<AdminPlace[]>(`${BASE}/places`));
  }

  createPlace(place: SavePlace): Promise<AdminPlace> {
    return firstValueFrom(this.http.post<AdminPlace>(`${BASE}/places`, place));
  }

  updatePlace(id: number, place: SavePlace): Promise<AdminPlace> {
    return firstValueFrom(this.http.put<AdminPlace>(`${BASE}/places/${id}`, place));
  }

  deletePlace(id: number): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`${BASE}/places/${id}`));
  }

  listRoutes(): Promise<AdminRouteSummary[]> {
    return firstValueFrom(this.http.get<AdminRouteSummary[]>(`${BASE}/routes`));
  }

  getRoute(id: number): Promise<AdminRouteDetail> {
    return firstValueFrom(this.http.get<AdminRouteDetail>(`${BASE}/routes/${id}`));
  }

  createRoute(route: SaveRoute): Promise<AdminRouteDetail> {
    return firstValueFrom(this.http.post<AdminRouteDetail>(`${BASE}/routes`, route));
  }

  updateRoute(id: number, route: SaveRoute): Promise<AdminRouteDetail> {
    return firstValueFrom(this.http.put<AdminRouteDetail>(`${BASE}/routes/${id}`, route));
  }

  deleteRoute(id: number): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`${BASE}/routes/${id}`));
  }

  replaceStops(
    routeId: number,
    stops: { placeId: number; stayMinutes: number; noteEn: string | null }[],
  ): Promise<AdminRouteDetail> {
    return firstValueFrom(
      this.http.put<AdminRouteDetail>(`${BASE}/routes/${routeId}/stops`, { stops }),
    );
  }

  replacePrices(
    routeId: number,
    prices: { vehicleClassId: number; priceTetri: number }[],
  ): Promise<AdminRouteDetail> {
    return firstValueFrom(
      this.http.put<AdminRouteDetail>(`${BASE}/routes/${routeId}/prices`, { prices }),
    );
  }

  listAddOns(): Promise<AdminAddOn[]> {
    return firstValueFrom(this.http.get<AdminAddOn[]>(`${BASE}/addons`));
  }

  createAddOn(addOn: SaveAddOn): Promise<AdminAddOn> {
    return firstValueFrom(this.http.post<AdminAddOn>(`${BASE}/addons`, addOn));
  }

  updateAddOn(id: number, addOn: SaveAddOn): Promise<AdminAddOn> {
    return firstValueFrom(this.http.put<AdminAddOn>(`${BASE}/addons/${id}`, addOn));
  }

  deleteAddOn(id: number): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`${BASE}/addons/${id}`));
  }

  listVehicleClasses(): Promise<VehicleClass[]> {
    return firstValueFrom(this.http.get<VehicleClass[]>(`${BASE}/vehicle-classes`));
  }

  getPriceMatrix(): Promise<PriceMatrix> {
    return firstValueFrom(this.http.get<PriceMatrix>(`${BASE}/price-matrix`));
  }
}
