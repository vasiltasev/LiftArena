import { useGetPublicGym, type PublicLocationResponse } from '@liftarena/shared/api';
import { useSelectedGym } from './SelectedGymProvider';

/**
 * The selected gym's open locations (id, name, time zone, hours), read from the public gym page, which everyone may
 * read. `GET /locations` is for staff (Locations.Read), so members got 403 there and every time on their screens fell
 * back to Skopje time. Same source as the web member portal.
 */
export function useGymLocations(): { data: PublicLocationResponse[] | undefined } {
  const { gym } = useSelectedGym();
  const page = useGetPublicGym(gym?.slug ?? '', { query: { enabled: Boolean(gym?.slug) } });
  return { data: page.data?.locations };
}
