import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Archive, ImageOff, Pencil, Plus, RotateCcw, Upload } from 'lucide-react';
import { useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import {
  archiveClassType,
  createClassType,
  createClassTypeUploadUrl,
  deleteClassTypeImage,
  getGetClassTypesQueryKey,
  setClassTypeImage,
  updateClassType,
  useGetClassTypes,
  useGetServices,
  type ClassTypeRequest,
  type ClassTypeResponse,
} from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { putToStorage, resizeImage } from '@/lib/storageUpload';

/** Calendar colours to choose from (decoration only: status is always text, DESIGN.md). */
export const classColors = [
  ['blue', '#3B82F6'],
  ['amber', '#F59E0B'],
  ['violet', '#8B5CF6'],
  ['green', '#10B981'],
  ['red', '#EF4444'],
  ['pink', '#EC4899'],
  ['teal', '#14B8A6'],
  ['slate', '#64748B'],
] as const;

/**
 * Class types (#120): what classes the gym runs. Each uses one Class service's allowance, so members know which offer
 * covers it. Archived, never deleted. Pictures go straight to storage and are checked by the API, like the logo.
 */
export function ClassTypesPanel({ gymId, canManage }: { gymId: string; canManage: boolean }) {
  const { t } = useTranslation();
  const [showArchived, setShowArchived] = useState(false);
  const [adding, setAdding] = useState(false);
  const types = useGetClassTypes(gymId, { includeArchived: true }, { query: { enabled: Boolean(gymId) } });
  const services = useGetServices(gymId, undefined, { query: { enabled: Boolean(gymId) && canManage } });
  const classServices = (services.data ?? []).filter((s) => s.kind === 'Class' && s.isActive);
  const visible = (types.data ?? []).filter((c) => showArchived || c.isActive);

  return (
    <div className="space-y-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <p className="text-sm text-muted-foreground">{t('classTypes.hint')}</p>
        {canManage && !adding && classServices.length > 0 && (
          <Button onClick={() => setAdding(true)}>
            <Plus aria-hidden />
            {t('classTypes.add')}
          </Button>
        )}
      </div>
      {canManage && services.isSuccess && classServices.length === 0 && <p className="text-sm">{t('classTypes.noClassService')}</p>}
      {adding && (
        <Card>
          <CardContent className="pt-6">
            <ClassTypeForm gymId={gymId} services={classServices} onDone={() => setAdding(false)} />
          </CardContent>
        </Card>
      )}
      {types.isPending && <Skeleton className="h-32 w-full" />}
      {types.isError && <ErrorMessage error={types.error} onRetry={() => void types.refetch()} />}
      {types.data?.length === 0 && !adding && <p className="text-muted-foreground">{t('classTypes.none')}</p>}
      <ul className="grid gap-3 sm:grid-cols-2">
        {visible.map((type) => (
          <ClassTypeCard key={type.id} gymId={gymId} type={type} services={classServices} canManage={canManage} />
        ))}
      </ul>
      {types.data?.some((c) => !c.isActive) && (
        <label className="flex items-center gap-2 text-sm text-muted-foreground">
          <input type="checkbox" className="size-4 accent-primary" checked={showArchived} onChange={(e) => setShowArchived(e.target.checked)} />
          {t('catalog.showArchived')}
        </label>
      )}
    </div>
  );
}

function useRefresh(gymId: string) {
  const queryClient = useQueryClient();
  return () => void queryClient.invalidateQueries({ queryKey: getGetClassTypesQueryKey(gymId) });
}

const toRequest = (type: ClassTypeResponse): ClassTypeRequest => ({
  name: type.name,
  serviceId: type.serviceId,
  color: type.color,
  defaultDurationMinutes: type.defaultDurationMinutes,
  defaultCapacity: type.defaultCapacity,
  defaultMinParticipants: type.defaultMinParticipants ?? null,
  description: type.description ?? null,
});

function ClassTypeCard({
  gymId,
  type,
  services,
  canManage,
}: {
  gymId: string;
  type: ClassTypeResponse;
  services: { id: string; name: string }[];
  canManage: boolean;
}) {
  const { t } = useTranslation();
  const refresh = useRefresh(gymId);
  const [editing, setEditing] = useState(false);
  const archive = useMutation({ mutationFn: () => archiveClassType(gymId, type.id), meta: { handlesErrors: true }, onSuccess: refresh });
  const restore = useMutation({ mutationFn: () => updateClassType(gymId, type.id, { ...toRequest(type), isActive: true }), onSuccess: refresh });
  const summary =
    type.defaultMinParticipants == null
      ? t('classTypes.summary', { minutes: type.defaultDurationMinutes, spots: type.defaultCapacity })
      : t('classTypes.summaryMin', { minutes: type.defaultDurationMinutes, spots: type.defaultCapacity, min: type.defaultMinParticipants });

  return (
    <li className={`space-y-3 rounded-lg border bg-surface p-4 ${type.isActive ? '' : 'opacity-70'}`}>
      <ClassPicture gymId={gymId} type={type} canEdit={canManage && type.isActive} />
      <div className="flex flex-wrap items-start justify-between gap-2">
        <div className="min-w-0 space-y-1">
          <p className="flex items-center gap-2 font-medium">
            <span aria-hidden className="size-3 shrink-0 rounded" style={{ backgroundColor: type.color }} />
            {type.name}
          </p>
          <p className="text-sm text-muted-foreground">{summary}</p>
          {type.serviceName && <p className="text-sm text-muted-foreground">{`${t('classTypes.service')}: ${type.serviceName}`}</p>}
          {type.description && <p className="text-sm">{type.description}</p>}
        </div>
        {!type.isActive && <Badge variant="warning">{t('catalog.archived')}</Badge>}
      </div>
      {canManage && !editing && (
        <div className="flex flex-wrap gap-1">
          {type.isActive ? (
            <>
              <Button variant="ghost" size="sm" onClick={() => setEditing(true)}>
                <Pencil aria-hidden />
                {t('staff.edit')}
                <span className="sr-only">: {type.name}</span>
              </Button>
              <Button variant="ghost" size="sm" disabled={archive.isPending} onClick={() => archive.mutate()}>
                <Archive aria-hidden />
                {t('catalog.archive')}
                <span className="sr-only">: {type.name}</span>
              </Button>
            </>
          ) : (
            <Button variant="ghost" size="sm" disabled={restore.isPending} onClick={() => restore.mutate()}>
              <RotateCcw aria-hidden />
              {t('catalog.restore')}
              <span className="sr-only">: {type.name}</span>
            </Button>
          )}
        </div>
      )}
      {(archive.isError || restore.isError) && <ErrorMessage error={archive.error ?? restore.error} />}
      {editing && (
        <div className="border-t pt-4">
          <ClassTypeForm gymId={gymId} type={type} services={services} onDone={() => setEditing(false)} />
        </div>
      )}
    </li>
  );
}

/** Uploads a picture: shrink in the browser (also drops photo metadata), upload link, PUT to storage, then tell the API. */
async function uploadPicture(gymId: string, id: string, file: Blob) {
  const blob = await resizeImage(file, 1200, 'image/jpeg');
  const link = await createClassTypeUploadUrl(gymId);
  await putToStorage(link.uploadUrl, blob);
  return setClassTypeImage(gymId, id, { fileName: link.fileName });
}

function ClassPicture({ gymId, type, canEdit }: { gymId: string; type: ClassTypeResponse; canEdit: boolean }) {
  const { t } = useTranslation();
  const refresh = useRefresh(gymId);
  const input = useRef<HTMLInputElement>(null);
  const onSaved = () => {
    refresh();
    toast.success(t('settings.saved'));
  };
  const upload = useMutation({ mutationFn: (file: Blob) => uploadPicture(gymId, type.id, file), meta: { handlesErrors: true }, onSuccess: onSaved });
  const remove = useMutation({ mutationFn: () => deleteClassTypeImage(gymId, type.id), meta: { handlesErrors: true }, onSuccess: onSaved });
  const busy = upload.isPending || remove.isPending;

  return (
    <div className="space-y-2">
      <div className="flex aspect-[16/7] items-center justify-center overflow-hidden rounded-md border" style={{ backgroundColor: `${type.color}22` }}>
        {type.imageUrl ? (
          <img src={type.imageUrl} alt={`${t('classTypes.picture')}: ${type.name}`} className="size-full object-cover" />
        ) : (
          <span className="flex items-center gap-2 text-sm text-muted-foreground">
            <ImageOff aria-hidden className="size-4" />
            {t('classTypes.noPicture')}
          </span>
        )}
      </div>
      {(upload.isError || remove.isError) && <ErrorMessage error={upload.error ?? remove.error} />}
      {canEdit && (
        <div className="flex flex-wrap gap-2">
          <input
            ref={input}
            type="file"
            accept="image/png,image/jpeg,image/webp"
            className="sr-only"
            aria-label={`${t('classTypes.picture')}: ${type.name}`}
            onChange={(event) => {
              const file = event.target.files?.[0];
              event.target.value = ''; // choosing the same file again still triggers a change
              if (file) {
                upload.mutate(file);
              }
            }}
          />
          <Button variant="outline" size="sm" disabled={busy} onClick={() => input.current?.click()}>
            <Upload aria-hidden />
            {type.imageUrl ? t('settings.replaceImage') : t('settings.uploadImage')}
            <span className="sr-only">: {type.name}</span>
          </Button>
          {type.imageUrl && (
            <Button variant="ghost" size="sm" disabled={busy} onClick={() => remove.mutate()}>
              {t('settings.removeImage')}
              <span className="sr-only">: {type.name}</span>
            </Button>
          )}
        </div>
      )}
    </div>
  );
}

const whole = (value: string, min: number, max: number) => /^\d+$/.test(value) && +value >= min && +value <= max;

function ClassTypeForm({
  gymId,
  type,
  services,
  onDone,
}: {
  gymId: string;
  type?: ClassTypeResponse;
  services: { id: string; name: string }[];
  onDone: () => void;
}) {
  const { t } = useTranslation();
  const refresh = useRefresh(gymId);
  const [name, setName] = useState(type?.name ?? '');
  const [serviceId, setServiceId] = useState(type?.serviceId ?? services[0]?.id ?? '');
  const [color, setColor] = useState(type?.color ?? classColors[0][1]);
  const [duration, setDuration] = useState(String(type?.defaultDurationMinutes ?? 60));
  const [capacity, setCapacity] = useState(String(type?.defaultCapacity ?? 12));
  const [minimum, setMinimum] = useState(type?.defaultMinParticipants == null ? '' : String(type.defaultMinParticipants));
  const [description, setDescription] = useState(type?.description ?? '');
  const [tried, setTried] = useState(false);

  const errors = {
    name: name.trim() ? undefined : 'common.required',
    duration: whole(duration, 5, 480) ? undefined : 'scheduling.duration_invalid',
    capacity: whole(capacity, 1, 500) ? undefined : 'scheduling.capacity_invalid',
    minimum: minimum === '' || (whole(minimum, 1, 500) && +minimum <= +capacity) ? undefined : 'scheduling.min_participants_invalid',
  };
  const fieldError = (code: string | undefined) => (tried && code ? { type: 'invalid', message: code } : undefined);

  const save = useMutation({
    mutationFn: () => {
      const body: ClassTypeRequest = {
        name,
        serviceId,
        color,
        defaultDurationMinutes: Number(duration),
        defaultCapacity: Number(capacity),
        defaultMinParticipants: minimum === '' ? null : Number(minimum),
        description: description || null,
      };
      return type ? updateClassType(gymId, type.id, body) : createClassType(gymId, body);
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
        if (Object.values(errors).every((e) => !e) && serviceId) {
          save.mutate();
        }
      }}
    >
      <div className="grid gap-4 sm:grid-cols-2">
        <Field id="class-type-name" label={t('settings.name')} error={fieldError(errors.name)}>
          <Input id="class-type-name" value={name} onChange={(e) => setName(e.target.value)} />
        </Field>
        <Field id="class-type-service" label={t('classTypes.service')}>
          <Select id="class-type-service" value={serviceId} onChange={(e) => setServiceId(e.target.value)}>
            {services.map((s) => (
              <option key={s.id} value={s.id}>
                {s.name}
              </option>
            ))}
          </Select>
        </Field>
      </div>
      <fieldset className="space-y-2">
        <legend className="text-sm font-medium">{t('classTypes.color')}</legend>
        <div className="flex flex-wrap gap-2">
          {classColors.map(([key, hex]) => (
            <label key={key} className="cursor-pointer">
              <input type="radio" name="class-type-color" className="peer sr-only" checked={color.toUpperCase() === hex} onChange={() => setColor(hex)} />
              <span className="sr-only">{t(`classTypes.colors.${key}`)}</span>
              <span
                aria-hidden
                className="block size-8 rounded-md ring-offset-2 ring-offset-background peer-checked:ring-2 peer-checked:ring-ring peer-focus-visible:ring-2 peer-focus-visible:ring-ring"
                style={{ backgroundColor: hex }}
              />
            </label>
          ))}
        </div>
        <p className="text-xs text-muted-foreground">{t('classTypes.colorHint')}</p>
      </fieldset>
      <div className="grid gap-4 sm:grid-cols-3">
        <Field id="class-type-duration" label={t('classTypes.duration')} error={fieldError(errors.duration)}>
          <Input id="class-type-duration" inputMode="numeric" value={duration} onChange={(e) => setDuration(e.target.value.trim())} />
        </Field>
        <Field id="class-type-capacity" label={t('classTypes.capacity')} error={fieldError(errors.capacity)}>
          <Input id="class-type-capacity" inputMode="numeric" value={capacity} onChange={(e) => setCapacity(e.target.value.trim())} />
        </Field>
        <Field id="class-type-minimum" label={t('classTypes.minimum')} optional error={fieldError(errors.minimum)}>
          <Input id="class-type-minimum" inputMode="numeric" value={minimum} onChange={(e) => setMinimum(e.target.value.trim())} />
        </Field>
      </div>
      <p className="text-xs text-muted-foreground">{t('classTypes.minimumHint')}</p>
      <Field id="class-type-description" label={t('catalog.description')} optional>
        <Input id="class-type-description" value={description} onChange={(e) => setDescription(e.target.value)} />
      </Field>
      {save.isError && <ErrorMessage error={save.error} />}
      <div className="flex gap-2">
        <Button type="submit" disabled={save.isPending}>
          {type ? t('common.save') : t('classTypes.add')}
        </Button>
        <Button type="button" variant="ghost" onClick={onDone}>
          {t('common.cancel')}
        </Button>
      </div>
    </form>
  );
}
