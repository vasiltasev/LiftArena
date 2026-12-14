import { useGetClassTypes, useGetLocations, useGetSpaces, useGetStaff, type LocationResponse } from '@liftarena/shared/api';
import { useGymAccess } from '@/gym/useGymAccess';

/**
 * What the schedule pages need around sessions (#122): the open locations, the chosen location's spaces, class types,
 * and trainers' names (staff list, for Owners and Managers; others see the schedule without names).
 */
export function useScheduleData(locationId: string) {
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gymId) } });
  const open: LocationResponse[] = (locations.data ?? []).filter((l) => l.isActive);
  const location = open.find((l) => l.id === locationId) ?? open.find((l) => access.canActAt(l.id)) ?? open[0];
  const spaces = useGetSpaces(gymId, location?.id ?? '', undefined, { query: { enabled: Boolean(location) } });
  const classTypes = useGetClassTypes(gymId, { includeArchived: true }, { query: { enabled: Boolean(gymId) } });
  const staff = useGetStaff(gymId, { query: { enabled: Boolean(gymId) && access.can('Staff.Read') } });
  const trainers = (staff.data ?? []).filter((s) => s.roles.includes('Trainer') && s.status === 'Active');
  const name = (gymUserId: string) => {
    const person = staff.data?.find((s) => s.gymUserId === gymUserId);
    return person ? `${person.firstName} ${person.lastName}`.trim() : null;
  };

  return {
    access,
    gymId,
    locations: open,
    location,
    spaces: (spaces.data ?? []).filter((s) => s.isActive),
    classTypes: classTypes.data ?? [],
    trainers,
    trainerName: name,
    isPending: locations.isPending || classTypes.isPending,
    error: locations.error ?? classTypes.error ?? spaces.error,
  };
}
