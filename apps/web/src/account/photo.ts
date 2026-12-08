import { ApiError, createPhotoUploadUrl, setMyPhoto, type MeResponse } from '@liftarena/shared/api';

/** Longest side of the uploaded photo. 512 px is sharp on the front desk's scan result and stays far below 2 MB. */
const maxSide = 512;
export const acceptedTypes = ['image/jpeg', 'image/png', 'image/webp'];

/**
 * Shrinks a chosen photo in the browser before it's uploaded (decision in #20): a 4 MB phone photo becomes ~50 kB,
 * and re-encoding through a canvas drops the EXIF metadata, including the GPS position phones store in photos.
 * `imageOrientation: 'from-image'` applies the EXIF rotation first, so portrait photos stay upright.
 */
export async function shrinkPhoto(file: Blob): Promise<Blob> {
  const bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' });
  const scale = Math.min(1, maxSide / Math.max(bitmap.width, bitmap.height));
  const canvas = document.createElement('canvas');
  canvas.width = Math.round(bitmap.width * scale);
  canvas.height = Math.round(bitmap.height * scale);
  canvas.getContext('2d')!.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
  bitmap.close();

  return new Promise((resolve, reject) =>
    canvas.toBlob((blob) => (blob ? resolve(blob) : reject(new ApiError(0, { code: 'identity.photo_invalid' }))), 'image/jpeg', 0.85),
  );
}

/**
 * The upload in three steps (the photo's bytes never pass through the API): ask the API for a short-lived signed
 * link → PUT the file straight to Blob Storage → tell the API which file to use; the API checks size and the file's
 * real type before accepting it. Returns the updated profile.
 */
export async function uploadPhoto(file: Blob, shrink: (file: Blob) => Promise<Blob> = shrinkPhoto): Promise<MeResponse> {
  const photo = await shrink(file);
  const link = await createPhotoUploadUrl();

  let response: Response;
  try {
    response = await fetch(link.uploadUrl, {
      method: 'PUT',
      headers: { 'x-ms-blob-type': 'BlockBlob', 'Content-Type': photo.type || 'image/jpeg' },
      body: photo,
    });
  } catch {
    throw new ApiError(0, undefined); // offline, or storage CORS not set up for this site
  }
  if (!response.ok) {
    throw new ApiError(response.status, { code: 'common.unexpected_error' });
  }

  return setMyPhoto({ fileName: link.fileName });
}
