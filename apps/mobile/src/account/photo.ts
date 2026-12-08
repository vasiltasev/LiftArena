import { ImageManipulator, SaveFormat } from 'expo-image-manipulator';
import * as ImagePicker from 'expo-image-picker';
import { ApiError, createPhotoUploadUrl, setMyPhoto, type MeResponse } from '@liftarena/shared/api';
import { reachableStorageUrl } from '@/lib/env';

/**
 * Profile photo on the phone (#20 decisions): the member picks a photo and crops it square, the app shrinks it to
 * 512 px and re-saves it as JPEG, which also drops the EXIF metadata (including the GPS position phones store), then
 * uploads it straight to Blob Storage with a signed link from the API. The API checks size and type before using it.
 * Returns null when the member cancels.
 */
export async function pickAndUploadPhoto(): Promise<MeResponse | null> {
  const picked = await ImagePicker.launchImageLibraryAsync({ mediaTypes: 'images', allowsEditing: true, aspect: [1, 1], quality: 1 });
  if (picked.canceled || !picked.assets[0]) {
    return null;
  }

  const rendered = await ImageManipulator.manipulate(picked.assets[0].uri).resize({ width: 512 }).renderAsync();
  const photo = await rendered.saveAsync({ compress: 0.85, format: SaveFormat.JPEG });
  return uploadPhoto(photo.uri);
}

/** The three steps: signed link → PUT to storage → tell the API. Separate from picking so it can be tested. */
export async function uploadPhoto(fileUri: string): Promise<MeResponse> {
  const body = await (await fetch(fileUri)).blob();
  const link = await createPhotoUploadUrl();

  let response: Response;
  try {
    response = await fetch(reachableStorageUrl(link.uploadUrl), {
      method: 'PUT',
      headers: { 'x-ms-blob-type': 'BlockBlob', 'Content-Type': 'image/jpeg' },
      body,
    });
  } catch {
    throw new ApiError(0, undefined);
  }
  if (!response.ok) {
    throw new ApiError(response.status, { code: 'common.unexpected_error' });
  }

  return setMyPhoto({ fileName: link.fileName });
}
