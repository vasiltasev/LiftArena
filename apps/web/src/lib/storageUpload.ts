import { ApiError } from '@liftarena/shared/api';

/**
 * PUTs a file straight to Blob Storage with a signed upload link from the API (the bytes never pass through the API).
 * Afterwards the caller tells the API which file to use, and the API checks it.
 */
export async function putToStorage(uploadUrl: string, file: Blob): Promise<void> {
  let response: Response;
  try {
    response = await fetch(uploadUrl, {
      method: 'PUT',
      headers: { 'x-ms-blob-type': 'BlockBlob', 'Content-Type': file.type || 'application/octet-stream' },
      body: file,
    });
  } catch {
    throw new ApiError(0, undefined); // offline, or storage CORS not set up for this site
  }
  if (!response.ok) {
    throw new ApiError(response.status, { code: 'common.unexpected_error' });
  }
}

/**
 * Redraws an image on a canvas at most `maxSide` px on its longest side. Re-encoding also drops metadata such as the
 * GPS position phones store in photos; `imageOrientation: 'from-image'` applies the EXIF rotation first.
 */
export async function resizeImage(file: Blob, maxSide: number, type: 'image/jpeg' | 'image/png', quality = 0.85): Promise<Blob> {
  const bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' });
  const scale = Math.min(1, maxSide / Math.max(bitmap.width, bitmap.height));
  const canvas = document.createElement('canvas');
  canvas.width = Math.round(bitmap.width * scale);
  canvas.height = Math.round(bitmap.height * scale);
  canvas.getContext('2d')!.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
  bitmap.close();

  return new Promise((resolve, reject) =>
    canvas.toBlob((blob) => (blob ? resolve(blob) : reject(new ApiError(0, { code: 'tenancy.image_invalid' }))), type, quality),
  );
}
