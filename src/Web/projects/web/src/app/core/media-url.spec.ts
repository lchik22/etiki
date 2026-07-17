import { mediaSrcset, mediaUrl, mediaVariantUrl } from './media-url';

describe('mediaUrl', () => {
  it('serves a key from the same-origin media path', () => {
    expect(mediaUrl('drivers/giorgi.webp')).toBe('/media/drivers/giorgi.webp');
  });

  it('encodes each segment but keeps the separators', () => {
    expect(mediaUrl('drivers/a b/c&d.webp')).toBe('/media/drivers/a%20b/c%26d.webp');
  });

  it('leaves a flat key usable', () => {
    expect(mediaUrl('logo.webp')).toBe('/media/logo.webp');
  });
});

describe('mediaVariantUrl', () => {
  it('derives the breakpoint rendition from an original key', () => {
    expect(mediaVariantUrl('images/abc123/original.jpg', 400)).toBe('/media/images/abc123/400.webp');
  });

  it('falls back to the stored key when no renditions can be derived', () => {
    expect(mediaVariantUrl('drivers/giorgi.webp', 400)).toBe('/media/drivers/giorgi.webp');
  });
});

describe('mediaSrcset', () => {
  it('covers every breakpoint for an original key', () => {
    expect(mediaSrcset('images/abc123/original.png')).toBe(
      '/media/images/abc123/400.webp 400w, /media/images/abc123/800.webp 800w, /media/images/abc123/1600.webp 1600w',
    );
  });

  it('is null when the key has no derivable renditions', () => {
    expect(mediaSrcset('drivers/giorgi.webp')).toBeNull();
  });
});
