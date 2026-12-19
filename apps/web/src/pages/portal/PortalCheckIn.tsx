import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useGetMyCheckInCredential } from '@liftarena/shared/api';
import { fromBase64Url, secondsLeft, windowAt } from '@liftarena/shared/checkin';
import { ErrorMessage } from '@/components/ErrorMessage';
import { QrCode } from '@/components/QrCode';
import { Notice } from '@/components/form';
import { entryCode } from '@/portal/qr';
import { usePortalGym } from '@/portal/usePortalGym';

/**
 * The member's QR code on the web (#208): the same rotating code as the phone (a new one every 30 seconds, so a
 * screenshot stops working), made in the browser from the secret the API gives. The server's clock is used, so a
 * computer with a wrong clock still shows a code for the right window. The secret stays in memory only.
 */
export default function PortalCheckIn() {
  const { t } = useTranslation();
  const { gymId } = usePortalGym();
  const credential = useGetMyCheckInCredential(gymId, { query: { enabled: Boolean(gymId), staleTime: Infinity, gcTime: 0 } });
  const [code, setCode] = useState<string | null>(null);
  const [left, setLeft] = useState(30);

  useEffect(() => {
    const c = credential.data;
    if (!c) {
      return;
    }

    const offset = Date.parse(c.serverTime) - Date.now();
    const secret = fromBase64Url(c.secret);
    let cancelled = false;
    const tick = () => {
      const now = Date.now() + offset;
      setLeft(secondsLeft(now));
      void entryCode(secret, c.version, c.gymUserId, windowAt(now)).then((next) => !cancelled && setCode(next));
    };
    tick();
    const timer = setInterval(tick, 1000);
    return () => {
      cancelled = true;
      clearInterval(timer);
    };
  }, [credential.data]);

  return (
    <div className="mx-auto flex max-w-md flex-col items-center gap-4 py-6 text-center">
      <h1 className="font-heading text-2xl font-bold">{t('portal.nav.checkIn')}</h1>
      {credential.isError && <ErrorMessage error={credential.error} onRetry={() => void credential.refetch()} />}
      {code && (
        <>
          <div className="rounded-2xl border bg-white p-4">
            <QrCode value={code} label={t('portal.qrLabel')} className="size-64" />
          </div>
          <p className="text-sm text-muted-foreground" aria-live="off">
            {t('portal.qrRefreshes', { seconds: left })}
          </p>
        </>
      )}
      <p className="text-sm text-muted-foreground">{t('portal.qrHow')}</p>
      <Notice icon={null}>{t('portal.qrPhone')}</Notice>
    </div>
  );
}
