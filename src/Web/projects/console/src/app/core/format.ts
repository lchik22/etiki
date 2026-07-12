import { HttpErrorResponse } from '@angular/common/http';

/** Formats integer tetri as a GEL amount with two decimals (12550 → "125.50"). */
export function formatGel(tetri: number): string {
  return (tetri / 100).toFixed(2);
}

/** Parses a GEL decimal string into integer tetri; null when not a valid amount. */
export function parseGelToTetri(value: string): number | null {
  const trimmed = value.trim();
  if (!/^\d+(\.\d{1,2})?$/.test(trimmed)) {
    return null;
  }
  return Math.round(parseFloat(trimmed) * 100);
}

/** Splits a comma- or pipe-separated text input into clean list items. */
export function parseList(value: string): string[] {
  return value
    .split(/[|,]/)
    .map((item) => item.trim())
    .filter((item) => item.length > 0);
}

/** Human-readable message from an API problem response, if it carries one. */
export function problemMessage(error: unknown): string | null {
  if (!(error instanceof HttpErrorResponse) || typeof error.error !== 'object' || !error.error) {
    return null;
  }
  const problem = error.error as { title?: string; detail?: string };
  const text = [problem.title, problem.detail].filter(Boolean).join(' ');
  return text.length > 0 ? text : null;
}
