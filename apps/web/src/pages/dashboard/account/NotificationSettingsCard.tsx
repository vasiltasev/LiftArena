import { useQueryClient } from '@tanstack/react-query';
import { Moon } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import {
  getGetMyNotificationPreferencesQueryKey,
  useGetMyNotificationPreferences,
  useSetMyNotificationPreferences,
  type NotificationChannel,
} from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { SectionCard } from './SectionCard';

/**
 * Which notifications also come by phone / email (#165, #171). Only categories that can be turned off are listed by the
 * API; the always-sent ones (class cancelled, failed payments...) aren't choices.
 */
export function NotificationSettingsCard() {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const preferences = useGetMyNotificationPreferences();
  const save = useSetMyNotificationPreferences({
    mutation: { onSuccess: (data) => queryClient.setQueryData(getGetMyNotificationPreferencesQueryKey(), data) },
  });

  return (
    <SectionCard title={t('notifications.settings')} description={t('notifications.settingsIntro')}>
      {preferences.isPending && <Skeleton className="h-40 w-full" />}
      {preferences.isError && <ErrorMessage error={preferences.error} onRetry={() => void preferences.refetch()} />}
      {preferences.data && (
        <table className="w-full text-sm">
          <thead>
            <tr className="text-left text-muted-foreground">
              <th className="py-2 font-medium" />
              <th className="w-20 py-2 text-center font-medium">{t('notifications.push')}</th>
              <th className="w-20 py-2 text-center font-medium">{t('notifications.email')}</th>
            </tr>
          </thead>
          <tbody>
            {preferences.data.map((p) => (
              <tr key={p.category} className="border-t">
                <th scope="row" className="py-2 text-left font-normal">
                  {t(`notifications.categories.${p.category}`)}
                </th>
                {(['Push', 'Email'] as NotificationChannel[]).map((channel) => {
                  const c = p.channels.find((x) => x.channel === channel);
                  return (
                    <td key={channel} className="py-2 text-center">
                      {c && (
                        <input
                          type="checkbox"
                          className="size-4"
                          aria-label={`${t(`notifications.categories.${p.category}`)}: ${t(channel === 'Push' ? 'notifications.push' : 'notifications.email')}`}
                          checked={c.enabled}
                          disabled={save.isPending}
                          onChange={(e) => save.mutate({ data: { changes: [{ category: p.category, channel, enabled: e.target.checked }] } })}
                        />
                      )}
                    </td>
                  );
                })}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      <p className="mt-4 flex gap-2 text-sm text-muted-foreground">
        <Moon aria-hidden className="mt-0.5 size-4 shrink-0" />
        {t('notifications.quietHours')}
      </p>
    </SectionCard>
  );
}
