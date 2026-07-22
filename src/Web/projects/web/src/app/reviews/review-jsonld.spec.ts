import { aggregateRatingJsonLd } from './review-jsonld';

describe('aggregateRatingJsonLd', () => {
  it('stays absent below three approved reviews', () => {
    expect(aggregateRatingJsonLd({ reviewCount: 0, averageRating: null })).toBeUndefined();
    expect(aggregateRatingJsonLd({ reviewCount: 2, averageRating: 5 })).toBeUndefined();
  });

  it('publishes the moderated aggregate at three reviews', () => {
    expect(aggregateRatingJsonLd({ reviewCount: 3, averageRating: 4.67 })).toEqual({
      '@type': 'AggregateRating',
      ratingValue: 4.67,
      reviewCount: 3,
      bestRating: 5,
      worstRating: 1,
    });
  });
});
