import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

export interface ImageUpload {
  originalKey: string;
  variants: { width: number; key: string }[];
}

@Injectable({ providedIn: 'root' })
export class MediaApi {
  private readonly http = inject(HttpClient);

  /** Uploads a photo to the public media bucket; the original key identifies the image set. */
  uploadImage(file: File): Promise<ImageUpload> {
    const form = new FormData();
    form.append('file', file, file.name);
    return firstValueFrom(this.http.post<ImageUpload>('/api/v1/admin/media/images', form));
  }
}
