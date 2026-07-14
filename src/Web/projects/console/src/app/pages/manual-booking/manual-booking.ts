import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import { AdminAddOn, AdminRouteSummary, DriverSummary, VehicleClass } from '../../core/api-types';
import { BookingsApi } from '../../core/bookings-api';
import { CatalogApi } from '../../core/catalog-api';
import { DriversApi } from '../../core/drivers-api';
import { formatGel, problemMessage } from '../../core/format';

@Component({
  selector: 'app-manual-booking',
  imports: [ReactiveFormsModule, RouterLink, TranslocoPipe],
  templateUrl: './manual-booking.html',
})
export class ManualBookingPage {
  private readonly api = inject(BookingsApi);
  private readonly catalog = inject(CatalogApi);
  private readonly driversApi = inject(DriversApi);
  private readonly router = inject(Router);
  private readonly transloco = inject(TranslocoService);

  protected readonly routes = signal<AdminRouteSummary[]>([]);
  protected readonly vehicleClasses = signal<VehicleClass[]>([]);
  protected readonly addOns = signal<AdminAddOn[]>([]);
  protected readonly drivers = signal<DriverSummary[]>([]);
  protected readonly loading = signal(true);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly formatGel = formatGel;

  protected readonly form = inject(NonNullableFormBuilder).group({
    routeSlug: ['', Validators.required],
    travelDate: ['', Validators.required],
    pickupTime: ['', Validators.required],
    pickupText: ['', Validators.required],
    dropoffText: [''],
    vehicleClassCode: ['', Validators.required],
    pax: [1, [Validators.required, Validators.min(1)]],
    addOnCodes: [[] as string[]],
    flightNumber: [''],
    notes: [''],
    adminNotes: [''],
    contactName: ['', Validators.required],
    contactEmail: ['', [Validators.required, Validators.email]],
    contactPhone: ['', Validators.required],
    dispatchMode: ['direct' as 'direct' | 'broadcast', Validators.required],
    directDriverId: [''],
  });

  constructor() {
    void this.loadOptions();
  }

  protected async save(event: Event): Promise<void> {
    event.preventDefault();
    if (this.form.invalid || this.saving()) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    const directDriverId = value.dispatchMode === 'direct' ? Number(value.directDriverId) : null;
    if (
      value.dispatchMode === 'direct' &&
      (!Number.isInteger(directDriverId) || directDriverId! <= 0)
    ) {
      this.error.set(this.transloco.translate('manualBooking.driverRequired'));
      return;
    }

    this.saving.set(true);
    this.error.set(null);
    try {
      const created = await this.api.create({
        routeSlug: value.routeSlug,
        travelDate: value.travelDate,
        pickupTime: value.pickupTime.length === 5 ? `${value.pickupTime}:00` : value.pickupTime,
        pickupText: value.pickupText.trim(),
        dropoffText: value.dropoffText.trim() || null,
        vehicleClassCode: value.vehicleClassCode,
        pax: value.pax,
        addOnCodes: value.addOnCodes,
        flightNumber: value.flightNumber.trim() || null,
        notes: value.notes.trim() || null,
        adminNotes: value.adminNotes.trim() || null,
        contactName: value.contactName.trim(),
        contactEmail: value.contactEmail.trim(),
        contactPhone: value.contactPhone.trim(),
        dispatchMode: value.dispatchMode,
        directDriverId,
      });
      await this.router.navigate(['/bookings', created.id]);
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.saving.set(false);
    }
  }

  private async loadOptions(): Promise<void> {
    try {
      const [routes, vehicleClasses, addOns, drivers] = await Promise.all([
        this.catalog.listRoutes(),
        this.catalog.listVehicleClasses(),
        this.catalog.listAddOns(),
        this.driversApi.list('active'),
      ]);
      this.routes.set(routes.filter((route) => route.published));
      this.vehicleClasses.set(vehicleClasses);
      this.addOns.set(addOns.filter((addOn) => addOn.active));
      this.drivers.set(drivers);
    } catch (error) {
      this.error.set(problemMessage(error) ?? this.transloco.translate('common.error'));
    } finally {
      this.loading.set(false);
    }
  }
}
