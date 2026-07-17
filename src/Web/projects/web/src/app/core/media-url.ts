/**
 * Public URL for an object key in the media bucket. Media is served from the
 * site's own origin, so the URL stays root-relative and needs no configured
 * origin on either the server or the browser. Each path segment is encoded, the
 * separators are not, so nested keys survive intact.
 */
export function mediaUrl(key: string): string {
  return `/media/${key.split('/').map(encodeURIComponent).join('/')}`;
}

/** The webp breakpoint widths every uploaded image set answers on. */
export const MEDIA_VARIANT_WIDTHS = [400, 800, 1600] as const;

export type MediaVariantWidth = (typeof MEDIA_VARIANT_WIDTHS)[number];

/**
 * Catalog records store the upload's original key; its sibling renditions are
 * `<set>/<width>.webp`. Keys outside this shape (hand-placed objects) have no
 * derivable renditions.
 */
const ORIGINAL_KEY_PATTERN = /^(.+)\/original\.[^/.]+$/;

/**
 * URL of the webp rendition at a breakpoint width, falling back to the stored
 * key itself when no renditions can be derived from it.
 */
export function mediaVariantUrl(key: string, width: MediaVariantWidth): string {
  const match = ORIGINAL_KEY_PATTERN.exec(key);
  return match ? mediaUrl(`${match[1]}/${width}.webp`) : mediaUrl(key);
}

/**
 * srcset covering every breakpoint rendition, or null when the key has none —
 * a null srcset attribute leaves the plain src in charge.
 */
export function mediaSrcset(key: string): string | null {
  if (!ORIGINAL_KEY_PATTERN.test(key)) {
    return null;
  }
  return MEDIA_VARIANT_WIDTHS.map((width) => `${mediaVariantUrl(key, width)} ${width}w`).join(', ');
}
