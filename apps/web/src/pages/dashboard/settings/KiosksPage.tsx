import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Tablet } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  getListKiosksQueryKey,
  newKioskPairingCode,
  registerKiosk,
  revokeKiosk,
  useListKiosks,
  type KioskResponse,
  type PairingCodeResponse,
} from '@liftarena/shared/api';
import { formatDateTime, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';
import { useDeskSetup } from '@/pages/dashboard/front-desk/deskLocation';

/** Times in this computer's zone: the person setting up the tablet is standing next to it. */
const localZone = Intl.DateTimeFormat().resolvedOptions().timeZone;

/**
 * Settings → Kiosks (#42): register a tablet at a location (and, if the gym has several, which access it checks), then
 * type the 6-digit code on the tablet at /kiosk. A new code re-pairs a reset tablet; revoking stops it at once.
 */
export default function KiosksPage() {
  const { t } = useTranslation();
  const access = useGymAccess();
  const desk = useDeskSetup();
  const gymId = desk.gymId;
  const kiosks = useListKiosks(gymId, { query: { enabled: Boolean(gymId) && access.can('Kiosks.Manage') } });
  const [pairing, setPairing] = useState<{ kioskName: string; code: PairingCodeResponse } | null>(null);

  if (access.gym && !access.isPending && !access.can('Kiosks.Manage')) {
    return <p className="text-muted-foreground">{t('settings.notAllowed')}</p>;
  }

  return (
    <div className="mx-auto max-w-4xl space-y-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('kiosks.title')}</h1>
        <p className="text-muted-foreground">{t('kiosks.hint')}</p>
      </div>
      {pairing && <PairingCode kioskName={pairing.kioskName} code={pairing.code} onDone={() => setPairing(null)} />}
      <RegisterKiosk onRegistered={(name, code) => setPairing({ kioskName: name, code })} />
      <Card>
        <CardHeader>
          <CardTitle>
            <h2 className="text-lg font-semibold">{t('kiosks.list')}</h2>
          </CardTitle>
        </CardHeader>
        <CardContent>
          {kiosks.isPending && <Skeleton className="h-24 w-full" />}
          {kiosks.isError && <ErrorMessage error={kiosks.error} onRetry={() => void kiosks.refetch()} />}
          {kiosks.data?.length === 0 && <p className="text-sm text-muted-foreground">{t('kiosks.none')}</p>}
          {kiosks.data && kiosks.data.length > 0 && (
            <ul className="divide-y">
              {kiosks.data.map((k) => (
                <KioskRow key={k.id} gymId={gymId} kiosk={k} locationName={desk.locations.find((l) => l.id === k.locationId)?.name ?? ''} onCode={(code) => setPairing({ kioskName: k.name, code })} />
              ))}
            </ul>
          )}
        </CardContent>
      </Card>
    </div>
  );
}

function RegisterKiosk({ onRegistered }: { onRegistered: (name: string, code: PairingCodeResponse) => void }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const desk = useDeskSetup();
  const [name, setName] = useState('');
  const [locationId, setLocationId] = useState('');
  const [serviceId, setServiceId] = useState('');
  const location = locationId || desk.location?.id || '';
  const register = useMutation({
    mutationFn: () => registerKiosk(desk.gymId, { name, locationId: location, serviceId: serviceId || null }),
    meta: { handlesErrors: true },
    onSuccess: (registered) => {
      void queryClient.invalidateQueries({ queryKey: getListKiosksQueryKey(desk.gymId) });
      onRegistered(registered.kiosk.name, registered.pairing);
      setName('');
    },
  });

  return (
    <Card>
      <CardHeader>
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('kiosks.add')}</h2>
        </CardTitle>
      </CardHeader>
      <CardContent>
        <form
          className="flex flex-wrap items-end gap-3"
          onSubmit={(e) => {
            e.preventDefault();
            if (name.trim() && location) register.mutate();
          }}
        >
          <Field id="kiosk-name" label={t('kiosks.name')}>
            <Input id="kiosk-name" value={name} maxLength={100} placeholder={t('kiosks.namePlaceholder')} onChange={(e) => setName(e.target.value)} />
          </Field>
          <label className="space-y-1 text-sm">
            <span className="font-medium">{t('kiosks.location')}</span>
            <select className="block h-9 rounded-md border border-input bg-transparent px-3" value={location} onChange={(e) => setLocationId(e.target.value)}>
              {desk.locations.map((l) => (
                <option key={l.id} value={l.id}>
                  {l.name}
                </option>
              ))}
            </select>
          </label>
          {desk.services.length > 1 && (
            <label className="space-y-1 text-sm">
              <span className="font-medium">{t('checkin.service')}</span>
              <select className="block h-9 rounded-md border border-input bg-transparent px-3" value={serviceId} onChange={(e) => setServiceId(e.target.value)}>
                <option value="">{t('kiosks.defaultService', { name: desk.services[0]!.name })}</option>
                {desk.services.slice(1).map((s) => (
                  <option key={s.id} value={s.id}>
                    {s.name}
                  </option>
                ))}
              </select>
            </label>
          )}
          <Button type="submit" disabled={!name.trim() || !location || register.isPending}>
            {t('kiosks.register')}
          </Button>
        </form>
        {register.isError && <ErrorMessage error={register.error} className="mt-3" />}
      </CardContent>
    </Card>
  );
}

function PairingCode({ kioskName, code, onDone }: { kioskName: string; code: PairingCodeResponse; onDone: () => void }) {
  const { t, i18n } = useTranslation();
  return (
    <div role="status" className="space-y-3 rounded-xl border-2 border-primary p-5">
      <p className="font-medium">{t('kiosks.pairWith', { name: kioskName })}</p>
      <ol className="list-decimal space-y-1 pl-5 text-sm text-muted-foreground">
        <li>{t('kiosks.step1', { url: `${window.location.origin}/kiosk` })}</li>
        <li>{t('kiosks.step2')}</li>
      </ol>
      <p className="font-mono text-5xl font-bold tracking-[0.3em]" aria-label={t('kiosks.codeLabel', { code: code.code.split('').join(' ') })}>
        {code.code}
      </p>
      <p className="text-sm text-muted-foreground">{t('kiosks.expires', { time: formatDateTime(code.expiresAt, i18n.language as Language, localZone) })}</p>
      <Button variant="outline" size="sm" onClick={onDone}>
        {t('kiosks.done')}
      </Button>
    </div>
  );
}

function KioskRow({ gymId, kiosk, locationName, onCode }: { gymId: string; kiosk: KioskResponse; locationName: string; onCode: (code: PairingCodeResponse) => void }) {
  const { t, i18n } = useTranslation();
  const queryClient = useQueryClient();
  const [confirm, setConfirm] = useState(false);
  const refresh = () => void queryClient.invalidateQueries({ queryKey: getListKiosksQueryKey(gymId) });
  const code = useMutation({ mutationFn: () => newKioskPairingCode(gymId, kiosk.id), onSuccess: onCode });
  const revoke = useMutation({ mutationFn: () => revokeKiosk(gymId, kiosk.id), onSuccess: refresh });
  const revoked = Boolean(kiosk.revokedAt);
  return (
    <li className="space-y-2 py-3">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <span className="flex items-center gap-3">
          <Tablet aria-hidden className="size-5 text-muted-foreground" />
          <span>
            <span className="block font-medium">{kiosk.name}</span>
            <span className="block text-sm text-muted-foreground">
              {locationName}
              {kiosk.lastSeenAt && ` · ${t('kiosks.lastSeen', { time: formatDateTime(kiosk.lastSeenAt, i18n.language as Language, localZone) })}`}
            </span>
          </span>
        </span>
        <span className="flex items-center gap-2">
          {revoked ? (
            <Badge variant="neutral">{t('kiosks.revoked')}</Badge>
          ) : kiosk.isPaired ? (
            <Badge variant="success">{t('kiosks.paired')}</Badge>
          ) : (
            <Badge variant="warning">{t('kiosks.notPaired')}</Badge>
          )}
          {!revoked && (
            <>
              <Button size="sm" variant="outline" disabled={code.isPending} onClick={() => code.mutate()}>
                {t('kiosks.newCode')}
              </Button>
              <Button size="sm" variant="ghost" onClick={() => setConfirm(true)}>
                {t('kiosks.revoke')}
              </Button>
            </>
          )}
        </span>
      </div>
      {confirm && !revoked && (
        <div role="alertdialog" aria-label={t('kiosks.revokeConfirm', { name: kiosk.name })} className="flex flex-wrap items-center gap-3 rounded-lg border border-danger p-3">
          <p className="text-sm">{t('kiosks.revokeConfirm', { name: kiosk.name })}</p>
          <Button variant="destructive" size="sm" disabled={revoke.isPending} onClick={() => revoke.mutate()}>
            {t('kiosks.revokeAction', { name: kiosk.name })}
          </Button>
          <Button variant="ghost" size="sm" onClick={() => setConfirm(false)}>
            {t('common.cancel')}
          </Button>
        </div>
      )}
      {(code.isError || revoke.isError) && <ErrorMessage error={code.error ?? revoke.error} />}
    </li>
  );
}
