import { ReviewSummary } from '../catalog/catalog-api';

export interface AggregateRatingJsonLd {
  '@type': 'AggregateRating';
  ratingValue: number;
  reviewCount: number;
  bestRating: 5;
  worstRating: 1;
}

/** Search markup stays absent until three moderated reviews support the average. */
export function aggregateRatingJsonLd(summary: ReviewSummary): AggregateRatingJsonLd | undefined {
  if (summary.reviewCount < 3 || summary.averageRating === null) {
    return undefined;
  }

  return {
    '@type': 'AggregateRating',
    ratingValue: summary.averageRating,
    reviewCount: summary.reviewCount,
    bestRating: 5,
    worstRating: 1,
  };
}
