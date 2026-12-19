import { useGetPublicGym } from '@liftarena/shared/api';
import { formatDate, formatTime, type Language } from '@liftarena/shared/format';
import type { ReactNode } from 'react';
import { zonedParts } from '@/pages/dashboard/schedule/time';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { usePortalGym } from '@/portal/usePortalGym';

/**
 * The gym's time zone (its first open location's): classes and slots are shown in the gym's time, not the browser's.
 * From the gym's public page: members may not list locations (that's for staff), but the public page shows them.
 */
export function useGymZone(): string {
  const { gym } = usePortalGym();
  const page = useGetPublicGym(gym?.slug ?? '', { query: { enabled: Boolean(gym) } });
  return page.data?.locations[0]?.timeZone ?? 'Europe/Skopje';
}

export const dayOf = (instant: string, zone: string) => zonedParts(instant, zone).date;

export function when(instant: string, language: Language, zone: string): string {
  return `${formatDate(dayOf(instant, zone), language)} · ${formatTime(instant, language, zone)}`;
}

export function Section({ title, action, children }: { title: string; action?: ReactNode; children: ReactNode }) {
  return (
    <Card>
      <CardHeader className="flex flex-row items-center justify-between gap-2">
        <CardTitle className="text-base">{title}</CardTitle>
        {action}
      </CardHeader>
      <CardContent className="space-y-2">{children}</CardContent>
    </Card>
  );
}
