import { inject } from '@angular/core';
import { ActivatedRouteSnapshot, ResolveFn } from '@angular/router';

import { CatalogApi, PublicDriver, PublicDriverDetail } from './catalog-api';

/**
 * Resolves the active driver list before activation so the directory renders on
 * the server. A catalog outage degrades to an empty directory rather than a
 * failed navigation.
 */
export const driversResolver: ResolveFn<PublicDriver[]> = async () => {
  try {
    return await inject(CatalogApi).drivers();
  } catch {
    return [];
  }
};

/**
 * Resolves a single active driver. An unknown id, or one belonging to a driver
 * who is not active, resolves to null so the profile can render a not-found
 * state instead of failing navigation.
 */
export const driverResolver: ResolveFn<PublicDriverDetail | null> = async (
  snapshot: ActivatedRouteSnapshot,
) => {
  const id = Number(snapshot.paramMap.get('id'));
  if (!Number.isInteger(id) || id <= 0) {
    return null;
  }
  try {
    return await inject(CatalogApi).driver(id);
  } catch {
    return null;
  }
};
