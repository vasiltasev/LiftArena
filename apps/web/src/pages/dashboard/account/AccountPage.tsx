import { useTranslation } from 'react-i18next';
import { useGetMe } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { DeleteAccountCard } from './DeleteAccountCard';
import { DetailsCard } from './DetailsCard';
import { DevicesCard } from './DevicesCard';
import { GymsCard } from './GymsCard';
import { PasswordCard } from './PasswordCard';
import { NotificationSettingsCard } from './NotificationSettingsCard';
import { PhotoCard } from './PhotoCard';

/**
 * Account (design/screens.md, every dashboard role): photo, personal details and language, my gyms, logged-in devices,
 * password, delete account. Each card loads and saves on its own, so one failing part doesn't block the others.
 */
export default function AccountPage() {
  const { t } = useTranslation();
  const me = useGetMe();

  return (
    <div className="mx-auto max-w-3xl space-y-6">
      <h1 className="font-heading text-2xl font-bold">{t('account.title')}</h1>
      {me.isPending && (
        <div className="space-y-4" aria-busy>
          <Skeleton className="h-32 w-full" />
          <Skeleton className="h-96 w-full" />
        </div>
      )}
      {me.isError && <ErrorMessage error={me.error} onRetry={() => void me.refetch()} />}
      {me.data && (
        <>
          <PhotoCard me={me.data} />
          <DetailsCard me={me.data} />
        </>
      )}
      <GymsCard />
      <NotificationSettingsCard />
      <DevicesCard />
      <PasswordCard />
      <DeleteAccountCard />
    </div>
  );
}
