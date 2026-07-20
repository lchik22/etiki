import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';

import { DisplayCurrency } from './display-currency';

describe('DisplayCurrency', () => {
  let currency: DisplayCurrency;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [DisplayCurrency, provideHttpClient(), provideHttpClientTesting()],
    });
    currency = TestBed.inject(DisplayCurrency);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('starts in GEL and formats integer tetri exactly', () => {
    expect(currency.format(12_550)).toBe('₾125.50');
  });

  it('divides the GEL amount by the selected NBG rate for display', async () => {
    const loading = currency.load();
    http.expectOne('/api/v1/fx-rates').flush({
      rateDate: '2099-01-02',
      rates: [
        { currencyCode: 'EUR', gelPerUnit: 3.1 },
        { currencyCode: 'USD', gelPerUnit: 2.5 },
      ],
    });
    await loading;

    currency.select('USD');
    expect(currency.format(12_550)).toBe('$50.20');
    currency.select('EUR');
    expect(currency.format(12_550)).toBe('€40.48');
  });

  it('keeps foreign currencies unavailable when the pair is incomplete', async () => {
    const loading = currency.load();
    http.expectOne('/api/v1/fx-rates').flush({
      rateDate: '2099-01-02',
      rates: [{ currencyCode: 'USD', gelPerUnit: 2.5 }],
    });
    await loading;

    currency.select('USD');
    expect(currency.selected()).toBe('GEL');
    expect(currency.format(12_550)).toBe('₾125.50');
  });
});
