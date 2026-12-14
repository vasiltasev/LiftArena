import { useMutation, useQuery } from '@tanstack/react-query';
import { CircleCheck, CircleX, Maximize, QrCode } from 'lucide-react';
import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ApiError, getKiosk, kioskScan, pairKiosk, type CheckInResponse, type KioskInfo } from '@liftarena/shared/api';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { resultSeconds, Scanner } from '@/pages/dashboard/front-desk/Scanner';

const storageKey = 'liftarena.kiosk';

interface StoredKiosk {
  token: string;
  kiosk: KioskInfo;
}

function readStored(): StoredKiosk | null {
  try {
    const text = localStorage.getItem(storageKey);
    return text ? (JSON.parse(text) as StoredKiosk) : null;
  } catch {
    return null;
  }
}

const kioskHeaders = (token: string) => ({ headers: { Authorization: `Kiosk ${token}` } });

/**
 * Kiosk mode (#42, design/screens.md): a tablet at the entrance, no staff login. Paired once with the 6-digit code from
 * Settings → Kiosks (the device token is kept in this browser), then always scanning: members hold their QR code to the
 * camera (or a USB scanner reads it), a full-screen green / red answer shows for 3 s, then back to idle. A revoked kiosk
 * goes back to the pairing screen.
 */
export default function KioskPage() {
  const [stored, setStored] = useState<StoredKiosk | null>(readStored);
  const [revoked, setRevoked] = useState(false);
  const forget = () => {
    localStorage.removeItem(storageKey);
    setStored(null);
    setRevoked(true);
  };

  if (!stored) {
    return (
      <Pairing
        revoked={revoked}
        onPaired={(paired) => {
          localStorage.setItem(storageKey, JSON.stringify(paired));
          setRevoked(false);
          setStored(paired);
        }}
      />
    );
  }
  return <Scanning stored={stored} onRevoked={forget} />;
}

function Pairing({ revoked, onPaired }: { revoked: boolean; onPaired: (paired: StoredKiosk) => void }) {
  const { t } = useTranslation();
  const [code, setCode] = useState('');
  const pair = useMutation({
    mutationFn: () => pairKiosk({ code }),
    meta: { handlesErrors: true },
    onSuccess: (paired) => onPaired({ token: paired.token, kiosk: paired.kiosk }),
  });
  return (
    <main className="flex min-h-dvh flex-col items-center justify-center gap-6 bg-canvas p-8 text-center">
      <h1 className="text-3xl font-bold">{t('kiosk.pairTitle')}</h1>
      <p className="max-w-md text-lg text-muted-foreground">{revoked ? t('kiosk.revoked') : t('kiosk.pairHint')}</p>
      <form
        className="flex flex-col items-center gap-4"
        onSubmit={(e) => {
          e.preventDefault();
          if (code.length === 6) pair.mutate();
        }}
      >
        <Input
          autoFocus
          inputMode="numeric"
          autoComplete="one-time-code"
          aria-label={t('kiosk.pairingCode')}
          value={code}
          onChange={(e) => setCode(e.target.value.replace(/\D/g, '').slice(0, 6))}
          className="h-16 w-64 text-center font-mono text-4xl tracking-[0.3em]"
        />
        {pair.isError && (
          <p role="alert" className="text-danger-text">
            {pair.error instanceof ApiError && pair.error.code === 'checkin.pairing_code_invalid'
              ? t('kiosk.codeInvalid')
              : pair.error instanceof ApiError && pair.error.status === 429
                ? t('errors.common.too_many_requests')
                : t('errors.common.unexpected_error')}
          </p>
        )}
        <Button type="submit" size="lg" disabled={code.length !== 6 || pair.isPending}>
          {t('kiosk.pair')}
        </Button>
      </form>
    </main>
  );
}

function Scanning({ stored, onRevoked }: { stored: StoredKiosk; onRevoked: () => void }) {
  const { t } = useTranslation();
  const [result, setResult] = useState<CheckInResponse | null>(null);
  const timer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const isRevoked = (error: unknown) => error instanceof ApiError && error.status === 401;

  // Checks the token when the page opens (and every few minutes): a revoked kiosk stops showing the idle screen.
  const me = useQuery({ queryKey: ['kiosk-me', stored.token], queryFn: () => getKiosk(kioskHeaders(stored.token)), refetchInterval: 5 * 60_000, retry: false });
  useEffect(() => {
    if (isRevoked(me.error)) onRevoked();
  }, [me.error, onRevoked]);
  useEffect(() => () => {
    if (timer.current) clearTimeout(timer.current);
  }, []);

  const scan = useMutation({
    mutationFn: (code: string) => kioskScan({ code }, kioskHeaders(stored.token)),
    meta: { handlesErrors: true },
    onSuccess: (answer) => {
      setResult(answer);
      if (timer.current) clearTimeout(timer.current);
      timer.current = setTimeout(() => setResult(null), resultSeconds * 1000);
    },
    onError: (error) => {
      if (isRevoked(error)) onRevoked();
    },
  });

  if (result) {
    const allowed = result.result === 'Allowed';
    return (
      <main
        role="status"
        aria-live="assertive"
        className={`flex min-h-dvh flex-col items-center justify-center gap-6 p-8 text-center ${allowed ? 'bg-success text-on-success' : 'bg-danger text-on-danger'}`}
      >
        {allowed ? <CircleCheck aria-hidden className="size-40" strokeWidth={1.5} /> : <CircleX aria-hidden className="size-40" strokeWidth={1.5} />}
        <h1 className="text-5xl font-bold">
          {allowed
            ? result.timeClock
              ? t(`checkin.timeClock.${result.timeClock}`)
              : result.person
                ? t('kiosk.welcomeName', { name: result.person.firstName })
                : t('checkin.allowed')
            : t('kiosk.notAllowed')}
        </h1>
        {result.denialReason && <p className="max-w-xl text-2xl">{t(`kiosk.reasons.${result.denialReason}`)}</p>}
        {result.remainingAfter != null && <p className="text-2xl">{t('kiosk.visitsLeft', { count: result.remainingAfter })}</p>}
      </main>
    );
  }

  return (
    <main className="flex min-h-dvh flex-col items-center justify-center gap-6 bg-canvas p-8 text-center">
      <p className="text-lg font-medium text-muted-foreground">
        {stored.kiosk.gymName} · {stored.kiosk.deviceName}
      </p>
      <QrCode aria-hidden className="size-24 text-primary" strokeWidth={1.25} />
      <h1 className="text-4xl font-bold">{t('kiosk.scan')}</h1>
      <p className="max-w-md text-xl text-muted-foreground">{t('kiosk.hint')}</p>
      <div className="w-full max-w-md">
        <Scanner kiosk onCode={(code) => scan.mutate(code)} busy={scan.isPending} />
      </div>
      {scan.isError && !isRevoked(scan.error) && (
        <p role="alert" className="text-danger-text">
          {t('kiosk.offline')}
        </p>
      )}
      <Button variant="ghost" size="sm" onClick={() => void document.documentElement.requestFullscreen?.()}>
        <Maximize aria-hidden />
        {t('kiosk.fullScreen')}
      </Button>
    </main>
  );
}
