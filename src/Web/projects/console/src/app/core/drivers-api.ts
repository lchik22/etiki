import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

import {
  DriverDetail,
  DriverDocumentType,
  DriverStatus,
  DriverSummary,
  SaveDriver,
  SaveVehicle,
} from './api-types';

const BASE = '/api/v1/admin/drivers';

@Injectable({ providedIn: 'root' })
export class DriversApi {
  private readonly http = inject(HttpClient);

  list(status?: DriverStatus): Promise<DriverSummary[]> {
    const params = status ? { params: { status } } : {};
    return firstValueFrom(this.http.get<DriverSummary[]>(BASE, params));
  }

  get(id: number): Promise<DriverDetail> {
    return firstValueFrom(this.http.get<DriverDetail>(`${BASE}/${id}`));
  }

  create(driver: SaveDriver): Promise<DriverDetail> {
    return firstValueFrom(this.http.post<DriverDetail>(BASE, driver));
  }

  update(id: number, driver: SaveDriver): Promise<DriverDetail> {
    return firstValueFrom(this.http.put<DriverDetail>(`${BASE}/${id}`, driver));
  }

  changeStatus(id: number, status: DriverStatus): Promise<DriverDetail> {
    return firstValueFrom(this.http.post<DriverDetail>(`${BASE}/${id}/status`, { status }));
  }

  setChecks(id: number, interviewDone: boolean, priceMatrixSignedOff: boolean): Promise<DriverDetail> {
    return firstValueFrom(
      this.http.put<DriverDetail>(`${BASE}/${id}/checks`, { interviewDone, priceMatrixSignedOff }),
    );
  }

  linkAccount(id: number, email: string, phone: string): Promise<DriverDetail> {
    return firstValueFrom(this.http.post<DriverDetail>(`${BASE}/${id}/account`, { email, phone }));
  }

  unlinkAccount(id: number): Promise<DriverDetail> {
    return firstValueFrom(this.http.delete<DriverDetail>(`${BASE}/${id}/account`));
  }

  addVehicle(driverId: number, vehicle: SaveVehicle): Promise<DriverDetail> {
    return firstValueFrom(this.http.post<DriverDetail>(`${BASE}/${driverId}/vehicles`, vehicle));
  }

  updateVehicle(driverId: number, vehicleId: number, vehicle: SaveVehicle): Promise<DriverDetail> {
    return firstValueFrom(
      this.http.put<DriverDetail>(`${BASE}/${driverId}/vehicles/${vehicleId}`, vehicle),
    );
  }

  deleteVehicle(driverId: number, vehicleId: number): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`${BASE}/${driverId}/vehicles/${vehicleId}`));
  }

  /** Uploads the file to the private docs bucket, then attaches it to the driver. */
  async uploadDocument(
    driverId: number,
    type: DriverDocumentType,
    file: File,
  ): Promise<DriverDetail> {
    const form = new FormData();
    form.append('file', file, file.name);
    const uploaded = await firstValueFrom(
      this.http.post<{ key: string }>('/api/v1/admin/docs', form),
    );
    return firstValueFrom(
      this.http.post<DriverDetail>(`${BASE}/${driverId}/documents`, {
        type,
        fileKey: uploaded.key,
      }),
    );
  }

  reviewDocument(
    driverId: number,
    documentId: number,
    status: 'approved' | 'rejected',
  ): Promise<DriverDetail> {
    return firstValueFrom(
      this.http.post<DriverDetail>(`${BASE}/${driverId}/documents/${documentId}/review`, { status }),
    );
  }

  documentUrl(driverId: number, documentId: number): Promise<{ url: string; expiresAtUtc: string }> {
    return firstValueFrom(
      this.http.get<{ url: string; expiresAtUtc: string }>(
        `${BASE}/${driverId}/documents/${documentId}/url`,
      ),
    );
  }

  deleteDocument(driverId: number, documentId: number): Promise<void> {
    return firstValueFrom(this.http.delete<void>(`${BASE}/${driverId}/documents/${documentId}`));
  }
}
