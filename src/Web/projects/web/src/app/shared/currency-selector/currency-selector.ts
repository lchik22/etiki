import { ChangeDetectionStrategy, Component, afterNextRender, inject } from '@angular/core';
import { TranslocoPipe } from '@jsverse/transloco';

import { DisplayCurrency } from '../../core/display-currency';

@Component({
  selector: 'app-currency-selector',
  imports: [TranslocoPipe],
  templateUrl: './currency-selector.html',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class CurrencySelector {
  protected readonly currency = inject(DisplayCurrency);

  constructor() {
    afterNextRender(() => void this.currency.load());
  }

  protected changed(event: Event): void {
    this.currency.select((event.target as HTMLSelectElement).value);
  }
}
