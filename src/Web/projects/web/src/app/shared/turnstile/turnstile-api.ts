/**
 * The action each public form declares on its widget. The API verifies a token
 * against the action its own endpoint expects, so a token solved on one form
 * cannot be spent on another. These values must match the server's constants.
 */
export const TURNSTILE_ACTIONS = {
  bookingSubmit: 'booking_submit',
  customTripSubmit: 'custom_trip_submit',
  driverApplicationSubmit: 'driver_application_submit',
} as const;

export type TurnstileAction = (typeof TURNSTILE_ACTIONS)[keyof typeof TURNSTILE_ACTIONS];

export interface TurnstileRenderOptions {
  sitekey: string;
  action: string;
  callback: (token: string) => void;
  'expired-callback': () => void;
  'timeout-callback': () => void;
  'error-callback': () => void;
}

export interface TurnstileApi {
  render(container: HTMLElement, options: TurnstileRenderOptions): string;
  reset(widgetId: string): void;
  remove(widgetId: string): void;
}
