import { mediaUrl } from './media-url';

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
