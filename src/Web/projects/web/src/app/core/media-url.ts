/**
 * Public URL for an object key in the media bucket. Media is served from the
 * site's own origin, so the URL stays root-relative and needs no configured
 * origin on either the server or the browser. Each path segment is encoded, the
 * separators are not, so nested keys survive intact.
 */
export function mediaUrl(key: string): string {
  return `/media/${key.split('/').map(encodeURIComponent).join('/')}`;
}
