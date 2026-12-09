import { createBrandingUploadUrl, setBrandingHero, setBrandingLogo, type BrandingResponse } from '@liftarena/shared/api';
import { putToStorage, resizeImage } from '@/lib/storageUpload';

export type BrandingImage = 'logo' | 'hero';

/**
 * Logos stay PNG (transparent backgrounds survive) at up to 512 px; hero photos become JPEG at up to 1600 px wide
 * enough for a phone or a page header. Both end far below the API's limits (1 MB / 3 MB).
 */
function shrink(image: BrandingImage, file: Blob): Promise<Blob> {
  return image === 'logo' ? resizeImage(file, 512, 'image/png') : resizeImage(file, 1600, 'image/jpeg', 0.82);
}

/** Same three steps as the profile photo: signed link → PUT to storage → the API checks the file and publishes it. */
export async function uploadBrandingImage(
  gymId: string,
  image: BrandingImage,
  file: Blob,
  resize: (image: BrandingImage, file: Blob) => Promise<Blob> = shrink,
): Promise<BrandingResponse> {
  const blob = await resize(image, file);
  const link = await createBrandingUploadUrl(gymId);
  await putToStorage(link.uploadUrl, blob);
  return image === 'logo' ? setBrandingLogo(gymId, { fileName: link.fileName }) : setBrandingHero(gymId, { fileName: link.fileName });
}
