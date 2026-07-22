import { PLATFORM_ID, afterNextRender, Component, inject, signal, viewChild } from '@angular/core';
import { isPlatformBrowser } from '@angular/common';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { TranslocoPipe, TranslocoService } from '@jsverse/transloco';

import {
  BookingApi,
  BookingQuote,
  BookingRequest,
  BookingWindow,
  PublicAddOn,
  PublicDriver,
  PublicRouteDetail,
  PublicRouteSummary,
} from '../../booking/booking-api';
import { Analytics } from '../../core/analytics';
import { DisplayCurrency } from '../../core/display-currency';
import { SeoService } from '../../seo.service';
import { CurrencySelector } from '../../shared/currency-selector/currency-selector';
import { TURNSTILE_ACTIONS } from '../../shared/turnstile/turnstile-api';
import { Turnstile } from '../../shared/turnstile/turnstile';

@Component({
  selector: 'app-book-booking',
  imports: [ReactiveFormsModule, RouterLink, Turnstile, TranslocoPipe, CurrencySelector],
  templateUrl: './book-booking.html',
})
export class BookBookingPage {
  private readonly api = inject(BookingApi);
  private readonly transloco = inject(TranslocoService);
  private readonly activatedRoute = inject(ActivatedRoute);
  private readonly analytics = inject(Analytics);
  private readonly platformId = inject(PLATFORM_ID);
  private readonly turnstile = viewChild(Turnstile);
  protected readonly currency = inject(DisplayCurrency);

  protected readonly routes = signal<PublicRouteSummary[]>([]);
  protected readonly route = signal<PublicRouteDetail | null>(null);
  protected readonly drivers = signal<PublicDriver[]>([]);
  protected readonly addOns = signal<PublicAddOn[]>([]);
  protected readonly selectedAddOns = signal<string[]>([]);
  protected readonly bookingWindow = signal<BookingWindow | null>(null);
  protected readonly loading = signal(true);
  protected readonly working = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly quote = signal<BookingQuote | null>(null);
  protected readonly returnedFromCheckout = signal(false);
  protected readonly turnstileAction = TURNSTILE_ACTIONS.bookingSubmit;
  protected turnstileToken = '';

  protected readonly form = inject(NonNullableFormBuilder).group({
    routeSlug: ['', Validators.required],
    travelDate: ['', Validators.required],
    pickupTime: ['', Validators.required],
    pickupText: ['', Validators.required],
    dropoffText: [''],
    vehicleClassCode: ['', Validators.required],
    pax: [1, [Validators.required, Validators.min(1)]],
    flightNumber: [''],
    notes: [''],
    contactName: ['', Validators.required],
    contactEmail: ['', [Validators.required, Validators.email]],
    contactPhone: ['', Validators.required],
    dispatchMode: ['broadcast' as 'direct' | 'broadcast'],
    directDriverId: [''],
    // Consent is requested only after a quote is shown, so it is enforced by
    // submit rather than making the pre-consent quote form invalid.
    acceptedTermsAndPrivacy: [false],
  });

  constructor() {
    inject(SeoService).apply({
      titleKey: 'booking.metaTitle',
      descriptionKey: 'booking.metaDescription',
      path: 'book',
    });
    afterNextRender(() => {
      if (this.activatedRoute.snapshot.queryParamMap.get('payment') === 'processing') {
        this.returnedFromCheckout.set(true);
        this.loading.set(false);
        return;
      }

      // Opening the booking page is the start of the funnel step the route CTA
      // leads into; the preselected route, when present, arrives as a query param.
      const preselected = this.activatedRoute.snapshot.queryParamMap.get('route');
      this.analytics.track('begin_booking', preselected ? { route: preselected } : undefined);
      void this.loadOptions();
    });
    this.form.valueChanges.subscribe(() => this.quote.set(null));
  }

  protected isAddOnSelected(code: string): boolean {
    return this.selectedAddOns().includes(code);
  }

  /**
   * Add-ons live outside the reactive form, so changing one must invalidate the
   * quote the same way a form edit does — the priced total depends on them.
   */
  protected toggleAddOn(code: string): void {
    this.selectedAddOns.update((codes) =>
      codes.includes(code) ? codes.filter((c) => c !== code) : [...codes, code],
    );
    this.quote.set(null);
  }

  protected matchingDrivers(): PublicDriver[] {
    const vehicleClass = this.form.controls.vehicleClassCode.value;
    return this.drivers().filter((driver) =>
      driver.vehicles.some((vehicle) => vehicle.vehicleClassCode === vehicleClass),
    );
  }

  protected async routeChanged(): Promise<void> {
    const slug = this.form.controls.routeSlug.value;
    this.form.controls.vehicleClassCode.setValue('');
    this.route.set(null);
    if (!slug) return;
    try {
      this.route.set(await this.api.route(slug));
    } catch {
      this.error.set(this.transloco.translate('booking.loadError'));
    }
  }

  protected async calculateQuote(): Promise<void> {
    if (this.form.invalid || this.working()) {
      this.form.markAllAsTouched();
      return;
    }

    const request = this.buildRequest('');
    if (!request) return;
    this.working.set(true);
    this.error.set(null);
    try {
      this.quote.set(await this.api.quote(request));
    } catch {
      this.error.set(this.transloco.translate('booking.quoteError'));
    } finally {
      this.working.set(false);
    }
  }

  protected async submit(): Promise<void> {
    if (
      !this.quote() ||
      !this.form.controls.acceptedTermsAndPrivacy.value ||
      !this.turnstileToken ||
      this.working()
    )
      return;
    const request = this.buildRequest(this.turnstileToken);
    if (!request) return;
    this.working.set(true);
    this.error.set(null);
    try {
      const result = await this.api.submit(request);
      this.analytics.track('submit_booking', {
        route: request.routeSlug,
        vehicleClass: request.vehicleClassCode,
      });
      if (isPlatformBrowser(this.platformId)) {
        globalThis.location.assign(result.checkoutUrl);
      }
    } catch {
      this.error.set(this.transloco.translate('booking.submitError'));
      this.turnstileToken = '';
      this.turnstile()?.reset();
    } finally {
      this.working.set(false);
    }
  }

  protected turnstileUnavailable(): void {
    this.turnstileToken = '';
    this.error.set(this.transloco.translate('booking.verificationUnavailable'));
  }

  private buildRequest(turnstileToken: string): BookingRequest | null {
    const value = this.form.getRawValue();
    const directDriverId = value.dispatchMode === 'direct' ? Number(value.directDriverId) : null;
    if (
      value.dispatchMode === 'direct' &&
      (!Number.isInteger(directDriverId) || directDriverId! <= 0)
    ) {
      this.error.set(this.transloco.translate('booking.driverRequired'));
      return null;
    }

    return {
      routeSlug: value.routeSlug,
      travelDate: value.travelDate,
      pickupTime: value.pickupTime.length === 5 ? `${value.pickupTime}:00` : value.pickupTime,
      pickupText: value.pickupText.trim(),
      dropoffText: value.dropoffText.trim() || null,
      vehicleClassCode: value.vehicleClassCode,
      pax: value.pax,
      addOnCodes: this.selectedAddOns(),
      flightNumber: value.flightNumber.trim() || null,
      notes: value.notes.trim() || null,
      contactName: value.contactName.trim(),
      contactEmail: value.contactEmail.trim(),
      contactPhone: value.contactPhone.trim(),
      locale: 'en',
      dispatchMode: value.dispatchMode,
      directDriverId,
      acceptedTermsAndPrivacy: value.acceptedTermsAndPrivacy,
      turnstileToken,
    };
  }

  private async loadOptions(): Promise<void> {
    try {
      const [routes, drivers, addOns, bookingWindow] = await Promise.all([
        this.api.routes(),
        this.api.drivers(),
        this.api.addOns(),
        this.api.bookingWindow(),
      ]);
      this.routes.set(routes);
      this.drivers.set(drivers);
      this.addOns.set(addOns);
      this.bookingWindow.set(bookingWindow);

      // Preselect the route when arriving from a route page CTA (?route=slug).
      const preselected = this.activatedRoute.snapshot.queryParamMap.get('route');
      if (preselected && routes.some((r) => r.slug === preselected)) {
        this.form.controls.routeSlug.setValue(preselected);
        await this.routeChanged();
      }
    } catch {
      this.error.set(this.transloco.translate('booking.loadError'));
    } finally {
      this.loading.set(false);
    }
  }
}
