import { useState } from 'react';
import { useGetCheckInServices, useGetLocations } from '@liftarena/shared/api';
import { useGymAccess } from '@/gym/useGymAccess';

const remembered = (key: string) => {
  try {
    return localStorage.getItem(key);
  } catch {
    return null;
  }
};

/**
 * Where this desk is (#41): an open location the person works at, remembered per gym on this computer (a reception PC
 * stays at one location). Plus the Access service a scan checks: the gym's first one unless the desk picks another
 * (e.g. the pool's entrance).
 */
export function useDeskSetup() {
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gymId) } });
  const services = useGetCheckInServices(gymId, { query: { enabled: Boolean(gymId) && access.can('CheckIns.Scan') } });
  const locationKey = `liftarena.desk.${gymId}.location`;
  const serviceKey = `liftarena.desk.${gymId}.service`;
  const [locationChoice, setLocationChoice] = useState(() => remembered(locationKey));
  const [serviceChoice, setServiceChoice] = useState(() => remembered(serviceKey));

  const mine = (locations.data ?? []).filter((l) => l.isActive && access.canActAt(l.id));
  const location = mine.find((l) => l.id === locationChoice) ?? mine[0] ?? null;
  const serviceList = services.data ?? [];
  const service = serviceList.find((s) => s.id === serviceChoice) ?? serviceList[0] ?? null;

  return {
    gymId,
    locations: mine,
    /** False when the gym has no open location at all (then the fix is adding one, not assigning staff). */
    gymHasOpenLocation: (locations.data ?? []).some((l) => l.isActive),
    location,
    services: serviceList,
    service,
    isPending: locations.isPending || services.isPending,
    chooseLocation: (id: string) => {
      setLocationChoice(id);
      localStorage.setItem(locationKey, id);
    },
    chooseService: (id: string) => {
      setServiceChoice(id);
      localStorage.setItem(serviceKey, id);
    },
  };
}
