import { useGetMyGymAccess, useGetMyGyms } from '@liftarena/shared/api';
import { useCurrentGym } from './currentGym';

/**
 * The dashboard's current gym and what the signed-in person may do there. Permissions come from the API
 * (GET /gyms/{id}/me, #25), so the web app never copies the role table: it only hides what isn't allowed, and the API
 * checks every request anyway.
 */
export function useGymAccess() {
  const gyms = useGetMyGyms();
  const gym = useCurrentGym(gyms.data);
  const access = useGetMyGymAccess(gym?.gymId ?? '', { query: { enabled: Boolean(gym) } });
  const permissions = new Set(access.data?.permissions ?? []);
  const isOwner = access.data?.roles.includes('Owner') ?? false;

  return {
    gym,
    /** The caller's own presence at this gym (e.g. a Manager can't remove themselves). */
    gymUserId: access.data?.gymUserId,
    isPending: gyms.isPending || (Boolean(gym) && access.isPending),
    error: gyms.error ?? access.error,
    /** Suspended, cancelled or trial ended: everything readable, changes refused by the API (#77). */
    readOnly: access.data?.gymReadOnly ?? false,
    can: (permission: string) => permissions.has(permission),
    /** Location scope, same rule as the API: Owners everywhere, other staff at their assigned locations. */
    canActAt: (locationId: string) => isOwner || (access.data?.locationIds.includes(locationId) ?? false),
  };
}
