import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Archive, Pencil, Plus, RotateCcw } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import {
  archiveService,
  createService,
  getGetServicesQueryKey,
  updateService,
  useGetServices,
  type ServiceKind,
  type ServiceResponse,
} from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';

export const serviceKinds: ServiceKind[] = ['Access', 'Class', 'SemiPersonal', 'Appointment', 'Facility'];

/** The gym's services (#30): what offers can include. Kind is chosen once; its settings show only where they apply. */
export function ServicesPanel({ gymId, canManage }: { gymId: string; canManage: boolean }) {
  const { t } = useTranslation();
  const [showArchived, setShowArchived] = useState(false);
  const [adding, setAdding] = useState(false);
  const services = useGetServices(gymId, { includeArchived: true }, { query: { enabled: Boolean(gymId) } });
  const visible = (services.data ?? []).filter((s) => showArchived || s.isActive);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="text-sm text-muted-foreground">{t('catalog.servicesHint')}</p>
        {canManage && !adding && (
          <Button onClick={() => setAdding(true)}>
            <Plus aria-hidden />
            {t('catalog.addService')}
          </Button>
        )}
      </div>
      {adding && (
        <Card>
          <CardContent className="pt-6">
            <ServiceForm gymId={gymId} onDone={() => setAdding(false)} />
          </CardContent>
        </Card>
      )}
      {services.isPending && <Skeleton className="h-32 w-full" />}
      {services.isError && <ErrorMessage error={services.error} onRetry={() => void services.refetch()} />}
      {services.data?.length === 0 && !adding && <p className="text-muted-foreground">{t('catalog.noServices')}</p>}
      <ul className="space-y-2">
        {visible.map((service) => (
          <ServiceRow key={service.id} gymId={gymId} service={service} canManage={canManage} />
        ))}
      </ul>
      {services.data?.some((s) => !s.isActive) && (
        <label className="flex items-center gap-2 text-sm text-muted-foreground">
          <input type="checkbox" className="size-4 accent-primary" checked={showArchived} onChange={(e) => setShowArchived(e.target.checked)} />
          {t('catalog.showArchived')}
        </label>
      )}
    </div>
  );
}

function ServiceRow({ gymId, service, canManage }: { gymId: string; service: ServiceResponse; canManage: boolean }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [editing, setEditing] = useState(false);
  const refresh = () => void queryClient.invalidateQueries({ queryKey: getGetServicesQueryKey(gymId) });
  const archive = useMutation({ mutationFn: () => archiveService(gymId, service.id), meta: { handlesErrors: true }, onSuccess: refresh });
  const restore = useMutation({
    mutationFn: () => updateService(gymId, service.id, { ...service, isActive: true }),
    onSuccess: refresh,
  });

  return (
    <li className="rounded-lg border bg-surface p-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0 space-y-1">
          <p className="font-medium">{service.name}</p>
          <div className="flex flex-wrap gap-1">
            <Badge variant="neutral">{t(`catalog.kinds.${service.kind}`)}</Badge>
            {service.kind === 'Appointment' && <Badge variant="neutral">{t('catalog.minutes', { count: service.durationMinutes ?? 60 })}</Badge>}
            {service.kind === 'Appointment' && service.requiresApproval && <Badge variant="info">{t('catalog.needsApproval')}</Badge>}
            {service.kind === 'Facility' && <Badge variant="neutral">{t(service.requiresBooking ? 'catalog.slots' : 'catalog.walkIn')}</Badge>}
            {!service.isActive && <Badge variant="warning">{t('catalog.archived')}</Badge>}
          </div>
          {service.description && <p className="text-sm text-muted-foreground">{service.description}</p>}
        </div>
        {canManage && !editing && (
          <div className="flex gap-1">
            {service.isActive ? (
              <>
                <Button variant="ghost" size="sm" onClick={() => setEditing(true)}>
                  <Pencil aria-hidden />
                  {t('staff.edit')}
                  <span className="sr-only">: {service.name}</span>
                </Button>
                <Button variant="ghost" size="sm" disabled={archive.isPending} onClick={() => archive.mutate()}>
                  <Archive aria-hidden />
                  {t('catalog.archive')}
                  <span className="sr-only">: {service.name}</span>
                </Button>
              </>
            ) : (
              <Button variant="ghost" size="sm" disabled={restore.isPending} onClick={() => restore.mutate()}>
                <RotateCcw aria-hidden />
                {t('catalog.restore')}
                <span className="sr-only">: {service.name}</span>
              </Button>
            )}
          </div>
        )}
      </div>
      {archive.isError && <ErrorMessage error={archive.error} className="mt-3" />}
      {editing && (
        <div className="mt-4 border-t pt-4">
          <ServiceForm gymId={gymId} service={service} onDone={() => setEditing(false)} />
        </div>
      )}
    </li>
  );
}

function ServiceForm({ gymId, service, onDone }: { gymId: string; service?: ServiceResponse; onDone: () => void }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [name, setName] = useState(service?.name ?? '');
  const [kind, setKind] = useState<ServiceKind>(service?.kind ?? 'Access');
  const [description, setDescription] = useState(service?.description ?? '');
  const [requiresApproval, setRequiresApproval] = useState(service?.requiresApproval ?? true);
  const [duration, setDuration] = useState(String(service?.durationMinutes ?? 60));
  const [requiresBooking, setRequiresBooking] = useState(service?.requiresBooking ?? false);
  const [tried, setTried] = useState(false);
  const nameError = name.trim() ? undefined : 'common.required';
  const durationError = kind === 'Appointment' && !(/^\d+$/.test(duration) && +duration >= 5 && +duration <= 480) ? 'billing.duration_invalid' : undefined;

  const save = useMutation({
    mutationFn: () => {
      const body = { name, description: description || null, requiresApproval, durationMinutes: kind === 'Appointment' ? Number(duration) : null, requiresBooking };
      return service ? updateService(gymId, service.id, body) : createService(gymId, { ...body, kind });
    },
    meta: { handlesErrors: true },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: getGetServicesQueryKey(gymId) });
      toast.success(t('settings.saved'));
      onDone();
    },
  });

  return (
    <form
      noValidate
      className="space-y-4"
      onSubmit={(event) => {
        event.preventDefault();
        setTried(true);
        if (!nameError && !durationError) {
          save.mutate();
        }
      }}
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <Field id="service-name" label={t('settings.name')} error={tried && nameError ? { type: 'required', message: nameError } : undefined}>
          <Input id="service-name" value={name} onChange={(e) => setName(e.target.value)} />
        </Field>
        <Field id="service-kind" label={t('catalog.kind')} hint={service ? t('catalog.kindFixed') : t(`catalog.kindHints.${kind}`)}>
          <Select id="service-kind" value={kind} disabled={Boolean(service)} onChange={(e) => setKind(e.target.value as ServiceKind)}>
            {serviceKinds.map((k) => (
              <option key={k} value={k}>
                {t(`catalog.kinds.${k}`)}
              </option>
            ))}
          </Select>
        </Field>
      </div>
      <Field id="service-description" label={t('catalog.description')} optional>
        <Input id="service-description" value={description} onChange={(e) => setDescription(e.target.value)} />
      </Field>
      {kind === 'Appointment' && (
        <div className="grid gap-4 sm:grid-cols-2">
          <Field id="service-duration" label={t('catalog.duration')} error={tried && durationError ? { type: 'range', message: durationError } : undefined}>
            <Input id="service-duration" inputMode="numeric" className="w-32" value={duration} onChange={(e) => setDuration(e.target.value.trim())} />
          </Field>
          <label className="flex items-center gap-2 self-end pb-2 text-sm">
            <input type="checkbox" className="size-4 accent-primary" checked={requiresApproval} onChange={(e) => setRequiresApproval(e.target.checked)} />
            {t('catalog.requiresApproval')}
          </label>
        </div>
      )}
      {kind === 'Facility' && (
        <label className="flex items-center gap-2 text-sm">
          <input type="checkbox" className="size-4 accent-primary" checked={requiresBooking} onChange={(e) => setRequiresBooking(e.target.checked)} />
          {t('catalog.requiresBooking')}
        </label>
      )}
      {save.isError && <ErrorMessage error={save.error} />}
      <div className="flex gap-2">
        <Button type="submit" disabled={save.isPending}>
          {service ? t('common.save') : t('catalog.addService')}
        </Button>
        <Button type="button" variant="ghost" onClick={onDone}>
          {t('common.cancel')}
        </Button>
      </div>
    </form>
  );
}
