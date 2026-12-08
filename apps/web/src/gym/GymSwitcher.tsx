import { Building2 } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { useGetMyGyms } from '@liftarena/shared/api';
import { Select } from '@/components/form';
import { isUsable, setCurrentGym, useCurrentGym } from './currentGym';

/**
 * Gym switcher in the dashboard's top bar. People in one gym just see its name; people in several pick from a list.
 * Switching is instant: nothing about the gym is in the login token (see currentGym.ts).
 */
export function GymSwitcher() {
  const { t } = useTranslation();
  const gyms = useGetMyGyms();
  const current = useCurrentGym(gyms.data);

  const usable = gyms.data?.filter(isUsable) ?? [];
  if (!current) {
    return null;
  }

  if (usable.length === 1) {
    return (
      <span className="flex min-w-0 items-center gap-2 text-sm font-medium">
        <Building2 aria-hidden className="size-4 shrink-0 text-muted-foreground" />
        <span className="truncate">{current.name}</span>
      </span>
    );
  }

  return (
    <label className="flex min-w-0 items-center gap-2">
      <Building2 aria-hidden className="size-4 shrink-0 text-muted-foreground" />
      <span className="sr-only">{t('account.switchGym')}</span>
      <Select value={current.gymId} onChange={(event) => setCurrentGym(event.target.value)} className="h-8 max-w-56">
        {usable.map((gym) => (
          <option key={gym.gymId} value={gym.gymId}>
            {gym.name}
          </option>
        ))}
      </Select>
    </label>
  );
}
