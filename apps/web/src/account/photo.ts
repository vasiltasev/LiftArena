import { createPhotoUploadUrl, setMyPhoto, type MeResponse } from '@liftarena/shared/api';
import { putToStorage, resizeImage } from '@/lib/storageUpload';

/** Longest side of the uploaded photo. 512 px is sharp on the front desk's scan result and stays far below 2 MB. */
const maxSide = 512;
export const acceptedTypes = ['image/jpeg', 'image/png', 'image/webp'];

/**
 * Shrinks a chosen photo in the browser before it's uploaded (decision in #20): a 4 MB phone photo becomes ~50 kB,
 * and re-encoding drops the EXIF metadata, including the GPS position phones store in photos.
 */
export function shrinkPhoto(file: Blob): Promise<Blob> {
  return resizeImage(file, maxSide, 'image/jpeg', 0.85);
}

/**
 * The upload in three steps (the photo's bytes never pass through the API): ask the API for a short-lived signed
 * link → PUT the file straight to Blob Storage → tell the API which file to use; the API checks size and the file's
 * real type before accepting it. Returns the updated profile.
 */
export async function uploadPhoto(file: Blob, shrink: (file: Blob) => Promise<Blob> = shrinkPhoto): Promise<MeResponse> {
  const photo = await shrink(file);
  const link = await createPhotoUploadUrl();
  await putToStorage(link.uploadUrl, photo);
  return setMyPhoto({ fileName: link.fileName });
}
