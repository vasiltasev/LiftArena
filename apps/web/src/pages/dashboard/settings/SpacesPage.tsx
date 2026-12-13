import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Archive, Pencil, Plus, RotateCcw } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { toast } from 'sonner';
import {
  archiveSpace,
  createSpace,
  getGetSpacesQueryKey,
  updateSpace,
  useGetLocations,
  useGetServices,
  useGetSpaces,
  type ServiceResponse,
  type SpaceRequest,
  type SpaceResponse,
} from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';

/**
 * Settings → Spaces (#120): rooms and areas per location. A space is either a room for classes or a facility (sauna,
 * court) tied to its Facility service; a facility booked in slots also says how long a slot is and how many fit. Owners
 * and Managers change spaces (Managers only at their own locations); everyone else only looks.
 */
export default function SpacesPage() {
  const { t } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gymId) } });
  const open = (locations.data ?? []).filter((l) => l.isActive);
  const [chosen, setChosen] = useState('');
  const locationId = open.some((l) => l.id === chosen) ? chosen : (open.find((l) => access.canActAt(l.id))?.id ?? open[0]?.id ?? '');
  const canManage = access.can('Schedule.Manage') && Boolean(locationId) && access.canActAt(locationId);

  return (
    <div className="mx-auto max-w-4xl space-y-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('spaces.title')}</h1>
        <p className="text-muted-foreground">{t('spaces.hint')}</p>
      </div>
      {!access.isPending && !access.gym && <p className="text-muted-foreground">{t('settings.noGym')}</p>}
      {locations.isError && <ErrorMessage error={locations.error} onRetry={() => void locations.refetch()} />}
      {locations.isPending && access.gym && <Skeleton className="h-40 w-full" />}
      {locations.isSuccess && open.length === 0 && (
        <p className="text-muted-foreground">
          <Link to="/dashboard/settings/locations" className="underline underline-offset-4">
            {t('spaces.noLocations')}
          </Link>
        </p>
      )}
      {locationId && (
        <>
          {open.length > 1 && (
            <Field id="spaces-location" label={t('spaces.location')}>
              <Select id="spaces-location" className="max-w-xs" value={locationId} onChange={(e) => setChosen(e.target.value)}>
                {open.map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.name}
                  </option>
                ))}
              </Select>
            </Field>
          )}
          <LocationSpaces key={locationId} gymId={gymId} locationId={locationId} canManage={canManage} />
        </>
      )}
    </div>
  );
}

function LocationSpaces({ gymId, locationId, canManage }: { gymId: string; locationId: string; canManage: boolean }) {
  const { t } = useTranslation();
  const [adding, setAdding] = useState(false);
  const [showArchived, setShowArchived] = useState(false);
  const spaces = useGetSpaces(gymId, locationId, { includeArchived: true }, { query: { enabled: Boolean(gymId) } });
  const services = useGetServices(gymId, undefined, { query: { enabled: Boolean(gymId) && canManage } });
  const facilities = (services.data ?? []).filter((s) => s.kind === 'Facility' && s.isActive);
  const visible = (spaces.data ?? []).filter((s) => showArchived || s.isActive);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        {!canManage && <p className="text-sm text-muted-foreground">{t('spaces.readOnly')}</p>}
        {canManage && !adding && (
          <Button className="ml-auto" onClick={() => setAdding(true)}>
            <Plus aria-hidden />
            {t('spaces.add')}
          </Button>
        )}
      </div>
      {adding && (
        <Card>
          <CardContent className="pt-6">
            <SpaceForm gymId={gymId} locationId={locationId} facilities={facilities} onDone={() => setAdding(false)} />
          </CardContent>
        </Card>
      )}
      {spaces.isPending && <Skeleton className="h-24 w-full" />}
      {spaces.isError && <ErrorMessage error={spaces.error} onRetry={() => void spaces.refetch()} />}
      {spaces.data?.length === 0 && !adding && <p className="text-muted-foreground">{t('spaces.none')}</p>}
      <ul className="space-y-2">
        {visible.map((space) => (
          <SpaceRow key={space.id} gymId={gymId} locationId={locationId} space={space} facilities={facilities} canManage={canManage} />
        ))}
      </ul>
      {spaces.data?.some((s) => !s.isActive) && (
        <label className="flex items-center gap-2 text-sm text-muted-foreground">
          <input type="checkbox" className="size-4 accent-primary" checked={showArchived} onChange={(e) => setShowArchived(e.target.checked)} />
          {t('catalog.showArchived')}
        </label>
      )}
    </div>
  );
}

function useRefresh(gymId: string, locationId: string) {
  const queryClient = useQueryClient();
  return () => void queryClient.invalidateQueries({ queryKey: getGetSpacesQueryKey(gymId, locationId) });
}

const toRequest = (space: SpaceResponse): SpaceRequest => ({
  name: space.name,
  capacity: space.capacity,
  serviceId: space.serviceId ?? null,
  slotMinutes: space.slotMinutes ?? null,
  slotCapacity: space.slotCapacity ?? null,
});

function SpaceRow({
  gymId,
  locationId,
  space,
  facilities,
  canManage,
}: {
  gymId: string;
  locationId: string;
  space: SpaceResponse;
  facilities: ServiceResponse[];
  canManage: boolean;
}) {
  const { t } = useTranslation();
  const refresh = useRefresh(gymId, locationId);
  const [editing, setEditing] = useState(false);
  const archive = useMutation({ mutationFn: () => archiveSpace(gymId, space.id), meta: { handlesErrors: true }, onSuccess: refresh });
  const restore = useMutation({ mutationFn: () => updateSpace(gymId, space.id, { ...toRequest(space), isActive: true }), onSuccess: refresh });

  return (
    <li className="rounded-lg border bg-surface p-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0 space-y-1">
          <p className="font-medium">{space.name}</p>
          <div className="flex flex-wrap gap-1">
            <Badge variant="neutral">{t('spaces.people', { count: space.capacity })}</Badge>
            {space.serviceName && <Badge variant="neutral">{t('spaces.facility', { name: space.serviceName })}</Badge>}
            {space.serviceId && (
              <Badge variant="neutral">
                {space.slotMinutes ? t('spaces.slots', { minutes: space.slotMinutes, perSlot: space.slotCapacity }) : t('spaces.walkIn')}
              </Badge>
            )}
            {!space.isActive && <Badge variant="warning">{t('catalog.archived')}</Badge>}
          </div>
        </div>
        {canManage && !editing && (
          <div className="flex gap-1">
            {space.isActive ? (
              <>
                <Button variant="ghost" size="sm" onClick={() => setEditing(true)}>
                  <Pencil aria-hidden />
                  {t('staff.edit')}
                  <span className="sr-only">: {space.name}</span>
                </Button>
                <Button variant="ghost" size="sm" disabled={archive.isPending} onClick={() => archive.mutate()}>
                  <Archive aria-hidden />
                  {t('catalog.archive')}
                  <span className="sr-only">: {space.name}</span>
                </Button>
              </>
            ) : (
              <Button variant="ghost" size="sm" disabled={restore.isPending} onClick={() => restore.mutate()}>
                <RotateCcw aria-hidden />
                {t('catalog.restore')}
                <span className="sr-only">: {space.name}</span>
              </Button>
            )}
          </div>
        )}
      </div>
      {(archive.isError || restore.isError) && <ErrorMessage error={archive.error ?? restore.error} className="mt-3" />}
      {editing && (
        <div className="mt-4 border-t pt-4">
          <SpaceForm gymId={gymId} locationId={locationId} space={space} facilities={facilities} onDone={() => setEditing(false)} />
        </div>
      )}
    </li>
  );
}

const whole = (value: string, min: number, max: number) => /^\d+$/.test(value) && +value >= min && +value <= max;

function SpaceForm({
  gymId,
  locationId,
  space,
  facilities,
  onDone,
}: {
  gymId: string;
  locationId: string;
  space?: SpaceResponse;
  facilities: ServiceResponse[];
  onDone: () => void;
}) {
  const { t } = useTranslation();
  const refresh = useRefresh(gymId, locationId);
  const [name, setName] = useState(space?.name ?? '');
  const [capacity, setCapacity] = useState(space ? String(space.capacity) : '');
  const [serviceId, setServiceId] = useState(space?.serviceId ?? '');
  const [slotMinutes, setSlotMinutes] = useState(space?.slotMinutes ? String(space.slotMinutes) : '45');
  const [slotCapacity, setSlotCapacity] = useState(space?.slotCapacity ? String(space.slotCapacity) : '');
  const [tried, setTried] = useState(false);
  const facility = facilities.find((f) => f.id === serviceId);
  const slots = Boolean(facility?.requiresBooking);

  const errors = {
    name: name.trim() ? undefined : 'common.required',
    capacity: whole(capacity, 1, 1000) ? undefined : 'scheduling.capacity_invalid',
    slotMinutes: !slots || whole(slotMinutes, 5, 480) ? undefined : 'scheduling.slot_minutes_invalid',
    slotCapacity: !slots || (whole(slotCapacity, 1, 1000) && +slotCapacity <= +capacity) ? undefined : 'scheduling.slot_capacity_invalid',
  };
  const fieldError = (code: string | undefined) => (tried && code ? { type: 'invalid', message: code } : undefined);

  const save = useMutation({
    mutationFn: () => {
      const body: SpaceRequest = {
        name,
        capacity: Number(capacity),
        serviceId: serviceId || null,
        slotMinutes: slots ? Number(slotMinutes) : null,
        slotCapacity: slots ? Number(slotCapacity) : null,
      };
      return space ? updateSpace(gymId, space.id, body) : createSpace(gymId, locationId, body);
    },
    meta: { handlesErrors: true },
    onSuccess: () => {
      refresh();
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
        if (Object.values(errors).every((e) => !e)) {
          save.mutate();
        }
      }}
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <Field id="space-name" label={t('settings.name')} error={fieldError(errors.name)}>
          <Input id="space-name" value={name} onChange={(e) => setName(e.target.value)} />
        </Field>
        <Field id="space-capacity" label={t('spaces.capacity')} hint={t('spaces.capacityHint')} error={fieldError(errors.capacity)}>
          <Input id="space-capacity" inputMode="numeric" className="w-32" value={capacity} onChange={(e) => setCapacity(e.target.value.trim())} />
        </Field>
      </div>
      <Field
        id="space-used-for"
        label={t('spaces.usedFor')}
        hint={facility ? t(slots ? 'spaces.slotsHint' : 'spaces.walkInHint') : undefined}
      >
        <Select id="space-used-for" value={serviceId} onChange={(e) => setServiceId(e.target.value)}>
          <option value="">{t('spaces.room')}</option>
          {facilities.map((f) => (
            <option key={f.id} value={f.id}>
              {t('spaces.facility', { name: f.name })}
            </option>
          ))}
        </Select>
      </Field>
      {slots && (
        <div className="grid gap-4 sm:grid-cols-2">
          <Field id="space-slot-minutes" label={t('spaces.slotMinutes')} error={fieldError(errors.slotMinutes)}>
            <Input id="space-slot-minutes" inputMode="numeric" className="w-32" value={slotMinutes} onChange={(e) => setSlotMinutes(e.target.value.trim())} />
          </Field>
          <Field id="space-slot-capacity" label={t('spaces.slotCapacity')} error={fieldError(errors.slotCapacity)}>
            <Input id="space-slot-capacity" inputMode="numeric" className="w-32" value={slotCapacity} onChange={(e) => setSlotCapacity(e.target.value.trim())} />
          </Field>
        </div>
      )}
      {save.isError && <ErrorMessage error={save.error} />}
      <div className="flex gap-2">
        <Button type="submit" disabled={save.isPending}>
          {space ? t('common.save') : t('spaces.add')}
        </Button>
        <Button type="button" variant="ghost" onClick={onDone}>
          {t('common.cancel')}
        </Button>
      </div>
    </form>
  );
}
