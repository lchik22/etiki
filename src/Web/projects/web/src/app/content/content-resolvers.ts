import { inject } from '@angular/core';
import { ActivatedRouteSnapshot, ResolveFn } from '@angular/router';

import { ContentApi, ContentPage, ContentPageKind, GuideSummary } from './content-api';

/**
 * Resolves one published page before activation, so its body is in the
 * server-rendered HTML rather than filled in after hydration.
 *
 * The route declares which kind it serves, and a page of the other kind
 * resolves to null. Guides live under /guides/<slug> and pages at /<slug>: if
 * either URL answered for both, the same content would be reachable at two
 * addresses and each would compete with the other in search results.
 *
 * A draft, an unknown slug, or an API failure all resolve to null, which the
 * page renders as not-found rather than failing navigation.
 *
 * Routes with a `:slug` parameter leave `fixedSlug` unset. A route at a fixed
 * path passes the slug its content is authored under.
 */
export function contentPageResolver(
  expectedKind: ContentPageKind,
  fixedSlug?: string,
): ResolveFn<ContentPage | null> {
  return async (snapshot: ActivatedRouteSnapshot) => {
    const slug = fixedSlug ?? snapshot.paramMap.get('slug');
    if (!slug) {
      return null;
    }

    try {
      const page = await inject(ContentApi).page(slug);
      return page.kind === expectedKind ? page : null;
    } catch {
      return null;
    }
  };
}

/** Published guides for the index. An outage degrades to an empty list. */
export const guidesResolver: ResolveFn<GuideSummary[]> = async () => {
  try {
    return await inject(ContentApi).guides();
  } catch {
    return [];
  }
};
