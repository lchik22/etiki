import { Component, inject, signal } from '@angular/core';
import { FormsModule, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import {
  DriverDetail,
  DriverDocumentType,
  DriverStatus,
  DriverVehicle,
} from '../../core/api-types';
import { DriversApi } from '../../core/drivers-api';
import { parseList, problemMessage } from '../../core/format';
import { MediaApi } from '../../core/media-api';

const NEXT_STATUSES: Record<DriverStatus, DriverStatus[]> = {
  applied: ['vetting', 'offboarded'],
  vetting: ['active', 'offboarded'],
  active: ['suspended'],
  suspended: ['active', 'offboarded'],
  offboarded: [],
};

const DOCUMENT_TYPES: DriverDocumentType[] = [
  'identity_document',
  'driving_licence',
  'vehicle_registration',
  'vehicle_insurance',
  'vehicle_photo',
  'agreement',
];

const CHECKLIST_ITEMS = [
  'profilePhoto',
  'identityDocument',
  'drivingLicence',
  'vehicleRegistration',
  'vehicleInsurance',
  'vehiclePhotos',
  'interviewDone',
  'agreementSigned',
  'priceMatrixSignedOff',
] as const;

@Component({
  selector: 'app-driver-detail',
  imports: [FormsModule, ReactiveFormsModule, RouterLink, TranslocoPipe],
  templateUrl: './driver-detail.html',
})
export class DriverDetailPage {
  private readonly api = inject(DriversApi);
  private readonly media = inject(MediaApi);
  private readonly transloco = inject(TranslocoService);
  private readonly driverId = Number(inject(ActivatedRoute).snapshot.paramMap.get('id'));

  protected readonly driver = signal<DriverDetail | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly notice = signal<string | null>(null);
  protected readonly busy = signal(false);
  protected readonly editingVehicleId = signal<number | null>(null);

  protected readonly documentTypes = DOCUMENT_TYPES;
  protected readonly checklistItems = CHECKLIST_ITEMS;
  protected uploadType: DriverDocumentType = 'identity_document';

  protected readonly profileForm = inject(NonNullableFormBuilder).group({
    displayName: ['', Validators.required],
    bioEn: [''],
    languages: [''],
    photo: [''],
    commissionPctOverride: [''],
  });

  protected readonly accountForm = inject(NonNullableFormBuilder).group({
    email: ['', [Validators.required, Validators.email]],
    phone: ['', Validators.required],
  });

  protected readonly vehicleForm = inject(NonNullableFormBuilder).group({
    vehicleClassId: ['1', Validators.required],
    make: ['', Validators.required],
    model: ['', Validators.required],
    year: ['', Validators.required],
    plate: ['', Validators.required],
    seats: ['4', Validators.required],
    photos: [''],
  });

  constructor() {
    void this.reload();
  }

  protected nextStatuses(status: DriverStatus): DriverStatus[] {
    return NEXT_STATUSES[status];
  }

  protected checklistValue(item: (typeof CHECKLIST_ITEMS)[number]): boolean {
    const driver = this.driver();
    return driver ? driver.checklist[item] : false;
  }

  protected async saveProfile(event: Event): Promise<void> {
    event.preventDefault();
    if (this.profileForm.invalid) {
      this.profileForm.markAllAsTouched();
      return;
    }

    const value = this.profileForm.getRawValue();
    await this.run(() => this.api.update(this.driverId, {
      displayName: value.displayName.trim(),
      bioEn: value.bioEn.trim().length > 0 ? value.bioEn.trim() : null,
      languages: parseList(value.languages),
      photo: value.photo.trim().length > 0 ? value.photo.trim() : null,
      commissionPctOverride:
        value.commissionPctOverride.trim().length > 0 ? Number(value.commissionPctOverride) : null,
    }));
  }

  protected async uploadProfilePhoto(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) {
      return;
    }
    try {
      const uploaded = await this.media.uploadImage(file);
      this.profileForm.controls.photo.setValue(uploaded.originalKey);
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      input.value = '';
    }
  }

  protected async linkAccount(event: Event): Promise<void> {
    event.preventDefault();
    if (this.accountForm.invalid) {
      this.accountForm.markAllAsTouched();
      return;
    }

    const value = this.accountForm.getRawValue();
    await this.run(async () => {
      const detail = await this.api.linkAccount(this.driverId, value.email.trim(), value.phone.trim());
      this.accountForm.reset();
      return detail;
    });
  }

  protected async unlinkAccount(): Promise<void> {
    await this.run(() => this.api.unlinkAccount(this.driverId));
  }

  protected async changeStatus(status: DriverStatus): Promise<void> {
    if (status === 'offboarded'
        && !globalThis.confirm(this.transloco.translate('driverDetail.offboardConfirm'))) {
      return;
    }
    await this.run(() => this.api.changeStatus(this.driverId, status));
  }

  protected async toggleCheck(item: 'interviewDone' | 'priceMatrixSignedOff'): Promise<void> {
    const driver = this.driver();
    if (!driver) {
      return;
    }
    const interviewDone =
      item === 'interviewDone' ? !driver.checklist.interviewDone : driver.checklist.interviewDone;
    const priceMatrixSignedOff = item === 'priceMatrixSignedOff'
      ? !driver.checklist.priceMatrixSignedOff
      : driver.checklist.priceMatrixSignedOff;
    await this.run(() => this.api.setChecks(this.driverId, interviewDone, priceMatrixSignedOff));
  }

  protected startEditVehicle(vehicle: DriverVehicle): void {
    this.vehicleForm.setValue({
      vehicleClassId: vehicle.vehicleClassId.toString(),
      make: vehicle.make,
      model: vehicle.model,
      year: vehicle.year.toString(),
      plate: vehicle.plate,
      seats: vehicle.seats.toString(),
      photos: vehicle.photos.join(', '),
    });
    this.editingVehicleId.set(vehicle.id);
  }

  protected startCreateVehicle(): void {
    this.vehicleForm.reset({ vehicleClassId: '1', seats: '4' });
    this.editingVehicleId.set(0);
  }

  protected async saveVehicle(event: Event): Promise<void> {
    event.preventDefault();
    if (this.vehicleForm.invalid) {
      this.vehicleForm.markAllAsTouched();
      return;
    }

    const value = this.vehicleForm.getRawValue();
    const vehicle = {
      vehicleClassId: Number(value.vehicleClassId),
      make: value.make.trim(),
      model: value.model.trim(),
      year: Number(value.year),
      plate: value.plate.trim(),
      seats: Number(value.seats),
      photos: parseList(value.photos),
    };
    const id = this.editingVehicleId();
    await this.run(async () => {
      if (id === 0) {
        await this.api.addVehicle(this.driverId, vehicle);
      } else if (id !== null) {
        await this.api.updateVehicle(this.driverId, id, vehicle);
      }
      this.editingVehicleId.set(null);
    });
  }

  protected async removeVehicle(vehicle: DriverVehicle): Promise<void> {
    if (!confirm(this.transloco.translate('common.confirmDelete', { name: vehicle.plate }))) {
      return;
    }
    await this.run(() => this.api.deleteVehicle(this.driverId, vehicle.id));
  }

  protected async uploadDocument(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) {
      return;
    }
    await this.run(() => this.api.uploadDocument(this.driverId, this.uploadType, file));
    input.value = '';
  }

  protected async reviewDocument(documentId: number, status: 'approved' | 'rejected'): Promise<void> {
    await this.run(() => this.api.reviewDocument(this.driverId, documentId, status));
  }

  protected async viewDocument(documentId: number): Promise<void> {
    try {
      const signed = await this.api.documentUrl(this.driverId, documentId);
      window.open(signed.url, '_blank', 'noopener');
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    }
  }

  protected async removeDocument(documentId: number): Promise<void> {
    if (!confirm(this.transloco.translate('common.confirmDelete', { name: `#${documentId}` }))) {
      return;
    }
    await this.run(() => this.api.deleteDocument(this.driverId, documentId));
  }

  private async run(action: () => Promise<DriverDetail | void>): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.error.set(null);
    this.notice.set(null);
    try {
      const result = await action();
      this.apply(result ?? (await this.api.get(this.driverId)));
      this.notice.set(this.transloco.translate('common.saved'));
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.busy.set(false);
    }
  }

  private async reload(): Promise<void> {
    try {
      this.apply(await this.api.get(this.driverId));
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    }
  }

  private apply(driver: DriverDetail): void {
    this.driver.set(driver);
    this.profileForm.setValue({
      displayName: driver.displayName,
      bioEn: driver.bioEn ?? '',
      languages: driver.languages.join(', '),
      photo: driver.photo ?? '',
      commissionPctOverride: driver.commissionPctOverride?.toString() ?? '',
    });
  }
}
