import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Laptop, LogOut } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { useNavigate } from 'react-router';
import { toast } from 'sonner';
import { getGetMySessionsQueryKey, logoutAll, revokeMySession, useGetMySessions } from '@liftarena/shared/api';
import { formatDateTime, type Language } from '@liftarena/shared/format';
import { useSignOut } from '@/auth/useAuth';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { SectionCard } from './SectionCard';

const timeZone = Intl.DateTimeFormat().resolvedOptions().timeZone;

/**
 * Logged-in devices (one server session per device, #19). Logging a device out ends its session on the server: its
 * refresh token stops working, and its access token runs out within 15 minutes. "Log out everywhere" includes this
 * browser.
 */
export function DevicesCard() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const signOut = useSignOut();
  const sessions = useGetMySessions();

  const revoke = useMutation({
    mutationFn: (id: string) => revokeMySession(id),
    onSuccess: () => {
      toast.success(t('account.deviceLoggedOut'));
      void queryClient.invalidateQueries({ queryKey: getGetMySessionsQueryKey() });
    },
  });

  const everywhere = useMutation({
    mutationFn: () => logoutAll(),
    onSuccess: async () => {
      await signOut();
      void navigate('/sign-in', { replace: true });
    },
  });

  const others = sessions.data?.filter((session) => !session.current) ?? [];

  return (
    <SectionCard title={t('account.devices')} description={t('account.devicesHint')}>
      {sessions.isPending && <Skeleton className="h-16 w-full" />}
      {sessions.isError && <ErrorMessage error={sessions.error} onRetry={() => void sessions.refetch()} />}
      {sessions.data && (
        <div className="space-y-4">
          <ul className="divide-y">
            {sessions.data.map((session) => (
              <li key={session.id} className="flex flex-wrap items-center justify-between gap-3 py-3 first:pt-0">
                <div className="flex min-w-0 items-start gap-3">
                  <Laptop aria-hidden className="mt-0.5 size-5 shrink-0 text-muted-foreground" />
                  <div className="min-w-0">
                    <p className="flex flex-wrap items-center gap-2 font-medium">
                      <span className="truncate">{session.deviceName}</span>
                      {session.current && <Badge variant="success">{t('account.thisDevice')}</Badge>}
                    </p>
                    <p className="text-sm text-muted-foreground">
                      {t('account.lastUsed', { time: formatDateTime(session.lastUsedAt, language, timeZone) })}
                    </p>
                  </div>
                </div>
                {!session.current && (
                  <Button variant="outline" size="sm" disabled={revoke.isPending} onClick={() => revoke.mutate(session.id)}>
                    {t('account.logOutDevice')}
                    <span className="sr-only">: {session.deviceName}</span>
                  </Button>
                )}
              </li>
            ))}
          </ul>
          {others.length === 0 && <p className="text-sm text-muted-foreground">{t('account.noOtherDevices')}</p>}
          <Button variant="destructive" disabled={everywhere.isPending} onClick={() => everywhere.mutate()}>
            <LogOut aria-hidden />
            {t('account.logOutEverywhere')}
          </Button>
        </div>
      )}
    </SectionCard>
  );
}
