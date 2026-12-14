import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Check, X } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { getGetClassRosterQueryKey, markAttendance, useGetClassRoster, type ClassSessionResponse, type RosterEntry } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';

const statusVariant: Record<string, 'success' | 'danger' | 'neutral' | 'warning'> = {
  Booked: 'neutral',
  Attended: 'success',
  NoShow: 'danger',
  Cancelled: 'neutral',
  LateCancelled: 'warning',
};

/**
 * Who booked a class, and who came (#125). Marking opens 30 minutes before the start and stays open for a day after the
 * end; a check-in at the gym marks people by itself, the job turns the rest into no-shows after the class.
 */
export function RosterCard({ gymId, session }: { gymId: string; session: ClassSessionResponse }) {
  const { t } = useTranslation();
  const roster = useGetClassRoster(gymId, session.id, { query: { enabled: Boolean(gymId) } });
  const [openedAt] = useState(() => Date.now()); // read once: render must be pure
  const canMark = openedAt >= Date.parse(session.startsAt) - 30 * 60_000 && openedAt <= Date.parse(session.endsAt) + 24 * 3_600_000;
  const shown = (roster.data ?? []).filter((r) => r.status !== 'Cancelled');

  return (
    <Card>
      <CardHeader className="space-y-1">
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('roster.title', { count: shown.length })}</h2>
        </CardTitle>
        <p className="text-sm text-muted-foreground">{t(canMark ? 'roster.hint' : 'roster.notYet')}</p>
      </CardHeader>
      <CardContent>
        {roster.isPending && <Skeleton className="h-24 w-full" />}
        {roster.isError && <ErrorMessage error={roster.error} onRetry={() => void roster.refetch()} />}
        {roster.isSuccess && shown.length === 0 && <p className="text-sm text-muted-foreground">{t('roster.empty')}</p>}
        <ul className="divide-y">
          {shown.map((entry) => (
            <Row key={entry.bookingId} gymId={gymId} sessionId={session.id} entry={entry} canMark={canMark} />
          ))}
        </ul>
      </CardContent>
    </Card>
  );
}

function Row({ gymId, sessionId, entry, canMark }: { gymId: string; sessionId: string; entry: RosterEntry; canMark: boolean }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const name = `${entry.firstName} ${entry.lastName}`.trim() || t('roster.unknown');
  const mark = useMutation({
    mutationFn: (attended: boolean) => markAttendance(gymId, entry.bookingId, { attended }),
    meta: { handlesErrors: true },
    onSuccess: () => void queryClient.invalidateQueries({ queryKey: getGetClassRosterQueryKey(gymId, sessionId) }),
  });
  const markable = canMark && entry.status !== 'LateCancelled';

  return (
    <li className="flex flex-wrap items-center gap-3 py-3">
      <span className="flex-1 font-medium">{name}</span>
      <Badge variant={statusVariant[entry.status] ?? 'neutral'}>{t(`roster.statuses.${entry.status}`)}</Badge>
      {markable && (
        <div className="flex gap-1">
          <Button variant="outline" size="sm" disabled={mark.isPending || entry.status === 'Attended'} onClick={() => mark.mutate(true)}>
            <Check aria-hidden />
            {t('roster.came')}
            <span className="sr-only">: {name}</span>
          </Button>
          <Button variant="outline" size="sm" disabled={mark.isPending || entry.status === 'NoShow'} onClick={() => mark.mutate(false)}>
            <X aria-hidden />
            {t('roster.noShow')}
            <span className="sr-only">: {name}</span>
          </Button>
        </div>
      )}
      {mark.isError && <ErrorMessage error={mark.error} className="w-full" />}
    </li>
  );
}
