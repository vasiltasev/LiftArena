import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Clock, Pencil, UserMinus } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { toast } from 'sonner';
import {
  getGetStaffQueryKey,
  removeStaffMember,
  setStaffLocations,
  setStaffClientLimit,
  setStaffRoles,
  useGetLocations,
  useGetStaff,
  type GymRole,
  type LocationResponse,
  type StaffMemberResponse,
} from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';
import { InviteForm, LocationChoice, PendingInvitations } from './InviteStaff';

const staffRoles: GymRole[] = ['Owner', 'Manager', 'FrontDesk', 'Trainer', 'Specialist'];
const managerMayHandle: GymRole[] = ['FrontDesk', 'Trainer', 'Specialist'];

/**
 * Staff (#26): invite people, see who is on the staff, and (Owner) change roles and locations or (Owner / Manager)
 * remove someone. Buttons follow the API's rules so people don't meet refusals; the API checks everything anyway.
 */
export default function StaffPage() {
  const { t } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const canRead = access.can('Staff.Read');
  const staff = useGetStaff(gymId, { query: { enabled: Boolean(gymId) && canRead } });
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gymId) && canRead } });

  return (
    <div className="mx-auto max-w-4xl space-y-6">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="space-y-1">
          <h1 className="font-heading text-2xl font-bold">{t('staff.title')}</h1>
          <p className="text-muted-foreground">{t('staff.hint')}</p>
        </div>
        {access.can('TimeClock.Manage') && (
          <Button asChild variant="outline">
            <Link to="/dashboard/staff/timesheets">
              <Clock aria-hidden />
              {t('timesheets.title')}
            </Link>
          </Button>
        )}
      </div>
      {!access.isPending && !access.gym && <p className="text-muted-foreground">{t('settings.noGym')}</p>}
      {access.gym && !access.isPending && !canRead && <p className="text-muted-foreground">{t('settings.notAllowed')}</p>}

      {access.can('Staff.Invite') && (
        <Card>
          <CardHeader>
            <CardTitle>
              <h2 className="text-lg font-semibold">{t('staff.invite')}</h2>
            </CardTitle>
          </CardHeader>
          <CardContent className="space-y-6">
            <InviteForm />
            <PendingInvitations />
          </CardContent>
        </Card>
      )}

      {staff.isError && <ErrorMessage error={staff.error} onRetry={() => void staff.refetch()} />}
      {staff.isPending && canRead && <Skeleton className="h-40 w-full" />}
      {staff.data && (
        <Card>
          <CardHeader>
            <CardTitle>
              <h2 className="text-lg font-semibold">{t('staff.team', { count: staff.data.length })}</h2>
            </CardTitle>
          </CardHeader>
          <CardContent>
            <ul className="divide-y">
              {staff.data.map((member) => (
                <StaffRow key={member.gymUserId} gymId={gymId} member={member} locations={locations.data ?? []} />
              ))}
            </ul>
          </CardContent>
        </Card>
      )}
    </div>
  );
}

function StaffRow({ gymId, member, locations }: { gymId: string; member: StaffMemberResponse; locations: LocationResponse[] }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const access = useGymAccess();
  const [mode, setMode] = useState<'view' | 'edit' | 'confirmRemove'>('view');
  const isOwner = access.can('Staff.AssignRoles');
  const staffRolesHere = member.roles.filter((r) => r !== 'Member');
  const mayRemove =
    access.can('Staff.Remove') &&
    (isOwner ||
      (member.gymUserId !== access.gymUserId &&
        staffRolesHere.every((r) => managerMayHandle.includes(r)) &&
        member.locationIds.every((id) => access.canActAt(id))));
  const name = `${member.firstName} ${member.lastName}`.trim() || member.email;
  const refresh = () => void queryClient.invalidateQueries({ queryKey: getGetStaffQueryKey(gymId) });

  const remove = useMutation({
    mutationFn: () => removeStaffMember(gymId, member.gymUserId),
    onSuccess: () => {
      refresh();
      toast.success(t('staff.removed', { name }));
    },
  });

  return (
    <li className="space-y-3 py-3 first:pt-0 last:pb-0">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div className="min-w-0 space-y-1">
          <Link to={`/dashboard/staff/${member.gymUserId}`} className="font-medium underline-offset-4 hover:underline">
            {name}
          </Link>
          <p className="truncate text-sm text-muted-foreground">{member.email}</p>
          <div className="flex flex-wrap gap-1">
            {member.roles.map((role) => (
              <Badge key={role} variant={role === 'Member' ? 'neutral' : 'brand'}>
                {t(`account.roles.${role}`)}
              </Badge>
            ))}
            {member.locationIds.map((id) => (
              <Badge key={id} variant="neutral">
                {locations.find((l) => l.id === id)?.name ?? '…'}
              </Badge>
            ))}
          </div>
        </div>
        {mode === 'view' && (
          <div className="flex gap-1">
            {isOwner && (
              <Button variant="ghost" size="sm" onClick={() => setMode('edit')}>
                <Pencil aria-hidden />
                {t('staff.edit')}
                <span className="sr-only">: {name}</span>
              </Button>
            )}
            {mayRemove && (
              <Button variant="ghost" size="sm" onClick={() => setMode('confirmRemove')}>
                <UserMinus aria-hidden />
                {t('staff.remove')}
                <span className="sr-only">: {name}</span>
              </Button>
            )}
          </div>
        )}
      </div>
      {mode === 'confirmRemove' && (
        <div role="alertdialog" aria-label={t('staff.removeConfirm', { name })} className="flex flex-wrap items-center gap-3 rounded-lg border border-danger p-3">
          <p className="text-sm">{t('staff.removeConfirm', { name })}</p>
          <div className="flex gap-2">
            <Button variant="destructive" size="sm" disabled={remove.isPending} onClick={() => remove.mutate()}>
              {t('staff.removeAction', { name })}
            </Button>
            <Button variant="ghost" size="sm" onClick={() => setMode('view')}>
              {t('common.cancel')}
            </Button>
          </div>
        </div>
      )}
      {remove.isError && <ErrorMessage error={remove.error} />}
      {member.roles.includes('Trainer') && <ClientLimit gymId={gymId} member={member} name={name} canEdit={access.can('Staff.EditProfile')} />}
      {mode === 'edit' && <EditStaff gymId={gymId} member={member} locations={locations} onDone={() => setMode('view')} />}
    </li>
  );
}

/** Owner only: roles (Member, if they have it, stays) and locations, saved together. */
/** A trainer's limit of semi-personal members at a time (#37); members choose among trainers with room. */
function ClientLimit({ gymId, member, name, canEdit }: { gymId: string; member: StaffMemberResponse; name: string; canEdit: boolean }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [value, setValue] = useState(String(member.maxSemiPersonalClients));
  const id = `max-clients-${member.gymUserId}`;
  const max = Number(value);
  const valid = Number.isInteger(max) && max >= 0 && max <= 200;
  const save = useMutation({
    mutationFn: () => setStaffClientLimit(gymId, member.gymUserId, { maxSemiPersonalClients: max }),
    meta: { handlesErrors: true },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: getGetStaffQueryKey(gymId) });
      toast.success(t('staff.maxClientsSaved', { name }));
    },
  });

  if (!canEdit) {
    return <p className="text-sm text-muted-foreground">{t('staff.maxClientsText', { count: member.maxSemiPersonalClients })}</p>;
  }

  return (
    <form
      className="flex flex-wrap items-end gap-2"
      onSubmit={(e) => {
        e.preventDefault();
        if (valid) save.mutate();
      }}
    >
      <div className="space-y-1">
        <label htmlFor={id} className="text-sm font-medium">
          {t('staff.maxClients')}
          <span className="sr-only">: {name}</span>
        </label>
        <Input id={id} type="number" inputMode="numeric" min={0} max={200} step={1} className="w-28" value={value} onChange={(e) => setValue(e.target.value)} />
      </div>
      <Button type="submit" size="sm" variant="outline" disabled={!valid || max === member.maxSemiPersonalClients || save.isPending}>
        {t('common.save')}
      </Button>
      {save.isError && <ErrorMessage error={save.error} />}
    </form>
  );
}

function EditStaff({ gymId, member, locations, onDone }: { gymId: string; member: StaffMemberResponse; locations: LocationResponse[]; onDone: () => void }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const [roles, setRoles] = useState<GymRole[]>(member.roles.filter((r) => r !== 'Member'));
  const [locationIds, setLocationIds] = useState<string[]>(member.locationIds);
  const save = useMutation({
    mutationFn: async () => {
      await setStaffRoles(gymId, member.gymUserId, { roles });
      await setStaffLocations(gymId, member.gymUserId, { locationIds });
    },
    meta: { handlesErrors: true },
    onSuccess: () => {
      void queryClient.invalidateQueries({ queryKey: getGetStaffQueryKey(gymId) });
      toast.success(t('common.saved'));
      onDone();
    },
  });

  const name = `${member.firstName} ${member.lastName}`.trim() || member.email;
  return (
    <section aria-label={`${t('staff.edit')}: ${name}`} className="space-y-4 rounded-lg border p-4">
      <fieldset className="space-y-2">
        <legend className="text-sm font-medium">{t('staff.roles')}</legend>
        <div className="flex flex-wrap gap-x-6 gap-y-2">
          {staffRoles.map((role) => (
            <label key={role} className="flex items-center gap-2 text-sm">
              <input
                type="checkbox"
                className="size-4 accent-primary"
                checked={roles.includes(role)}
                onChange={(event) => setRoles(event.target.checked ? [...roles, role] : roles.filter((r) => r !== role))}
              />
              {t(`account.roles.${role}`)}
            </label>
          ))}
        </div>
      </fieldset>
      <LocationChoice locations={locations.filter((l) => l.isActive)} selected={locationIds} onChange={setLocationIds} />
      {save.isError && <ErrorMessage error={save.error} />}
      <div className="flex gap-2">
        <Button size="sm" disabled={roles.length === 0 || save.isPending} onClick={() => save.mutate()}>
          {t('common.save')}
        </Button>
        <Button size="sm" variant="ghost" onClick={onDone}>
          {t('common.cancel')}
        </Button>
      </div>
    </section>
  );
}
