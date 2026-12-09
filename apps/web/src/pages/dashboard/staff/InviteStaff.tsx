import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Mail, RotateCw, X } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import {
  ApiError,
  cancelStaffInvitation,
  getGetStaffInvitationsQueryKey,
  inviteStaff,
  resendStaffInvitation,
  useGetLocations,
  useGetStaffInvitations,
  type GymRole,
  type LocationResponse,
} from '@liftarena/shared/api';
import { errorKey } from '@liftarena/shared/i18n';
import { emailSchema } from '@liftarena/shared/validation';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';

/** Roles an Owner can invite; a Manager only the last three (same rule as the API's StaffRules). */
const ownerRoles: GymRole[] = ['Owner', 'Manager', 'FrontDesk', 'Trainer', 'Specialist'];
const managerRoles: GymRole[] = ['FrontDesk', 'Trainer', 'Specialist'];

/** Locations someone may invite to: Owners all active ones, Managers their own (the API checks again). */
export function useInvitableLocations() {
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const locations = useGetLocations(gymId, { query: { enabled: Boolean(gymId) } });
  return (locations.data ?? []).filter((l) => l.isActive && access.canActAt(l.id));
}

/**
 * Invite someone by email (#26): one role, and for everyone but an Owner the locations they'll work at. The email
 * goes out from the server's outbox; the link in it is valid for 7 days.
 */
export function InviteForm() {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const isOwner = access.can('Staff.AssignRoles');
  const roles = isOwner ? ownerRoles : managerRoles;
  const locations = useInvitableLocations();
  const [email, setEmail] = useState('');
  const [role, setRole] = useState<GymRole>('Trainer');
  const [picked, setPicked] = useState<string[]>([]);
  const [tried, setTried] = useState(false);

  // One location? Then there's nothing to choose.
  const locationIds = locations.length === 1 ? [locations[0]!.id] : picked;
  const emailError = emailSchema.safeParse(email.trim()).success ? undefined : 'common.email_invalid';
  const locationsError = role !== 'Owner' && locationIds.length === 0 ? 'tenancy.locations_required' : undefined;

  const invite = useMutation({
    mutationFn: () => inviteStaff(gymId, { email: email.trim(), role, locationIds: role === 'Owner' ? [] : locationIds }),
    meta: { handlesErrors: true },
    onSuccess: (invitation) => {
      void queryClient.invalidateQueries({ queryKey: getGetStaffInvitationsQueryKey(gymId) });
      toast.success(t('staff.invited', { email: invitation.email }));
      setEmail('');
      setPicked([]);
      setTried(false);
    },
  });

  const submit = () => {
    setTried(true);
    if (!emailError && !locationsError) {
      invite.mutate();
    }
  };

  return (
    <form
      noValidate
      className="space-y-4"
      onSubmit={(event) => {
        event.preventDefault();
        submit();
      }}
    >
      <div className="grid gap-4 sm:grid-cols-[1fr_12rem]">
        <Field id="invite-email" label={t('auth.email')} error={tried && emailError ? { type: 'invalid', message: emailError } : undefined}>
          <Input id="invite-email" type="email" autoComplete="off" value={email} onChange={(event) => setEmail(event.target.value)} />
        </Field>
        <Field id="invite-role" label={t('staff.role')}>
          <Select id="invite-role" value={role} onChange={(event) => setRole(event.target.value as GymRole)}>
            {roles.map((r) => (
              <option key={r} value={r}>
                {t(`account.roles.${r}`)}
              </option>
            ))}
          </Select>
        </Field>
      </div>
      {role === 'Owner' ? (
        <p className="text-sm text-muted-foreground">{t('staff.ownerEverywhere')}</p>
      ) : (
        <LocationChoice
          locations={locations}
          selected={locationIds}
          onChange={setPicked}
          error={tried ? locationsError : undefined}
        />
      )}
      {invite.isError && <ErrorMessage error={invite.error} />}
      <Button type="submit" disabled={invite.isPending}>
        <Mail aria-hidden />
        {t('staff.sendInvitation')}
      </Button>
    </form>
  );
}

/** Checkboxes for locations, with the API's error code when none is chosen. */
export function LocationChoice({
  locations,
  selected,
  onChange,
  error,
}: {
  locations: LocationResponse[];
  selected: string[];
  onChange: (ids: string[]) => void;
  error?: string | undefined;
}) {
  const { t } = useTranslation();
  if (locations.length === 0) {
    return <p className="text-sm text-muted-foreground">{t('staff.noLocations')}</p>;
  }
  return (
    <fieldset className="space-y-2">
      <legend className="text-sm font-medium">{t('staff.locations')}</legend>
      <div className="flex flex-wrap gap-x-6 gap-y-2">
        {locations.map((location) => (
          <label key={location.id} className="flex items-center gap-2 text-sm">
            <input
              type="checkbox"
              className="size-4 accent-primary"
              checked={selected.includes(location.id)}
              disabled={locations.length === 1}
              onChange={(event) => onChange(event.target.checked ? [...selected, location.id] : selected.filter((id) => id !== location.id))}
            />
            {location.name}
          </label>
        ))}
      </div>
      {error && (
        <p role="alert" className="text-sm text-danger-text">
          {t(errorKey(error))}
        </p>
      )}
    </fieldset>
  );
}

/** Invitations not accepted yet, with Resend (new link, old one stops working) and Cancel. */
export function PendingInvitations() {
  const { t, i18n } = useTranslation();
  const queryClient = useQueryClient();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const invitations = useGetStaffInvitations(gymId, { query: { enabled: Boolean(gymId) && access.can('Staff.Read') } });
  const refresh = () => void queryClient.invalidateQueries({ queryKey: getGetStaffInvitationsQueryKey(gymId) });
  const resend = useMutation({
    mutationFn: (id: string) => resendStaffInvitation(gymId, id),
    onSuccess: () => {
      refresh();
      toast.success(t('staff.resent'));
    },
  });
  const cancel = useMutation({ mutationFn: (id: string) => cancelStaffInvitation(gymId, id), onSuccess: refresh });

  if (invitations.isPending) {
    return <Skeleton className="h-12 w-full" />;
  }
  if (invitations.isError) {
    return <ErrorMessage error={invitations.error} onRetry={() => void invitations.refetch()} />;
  }
  if (invitations.data.length === 0) {
    return null;
  }

  const date = new Intl.DateTimeFormat(i18n.language === 'mk' ? 'mk-MK' : 'en-GB', { dateStyle: 'medium' });
  return (
    <section className="space-y-2">
      <h3 className="text-sm font-semibold">{t('staff.pending')}</h3>
      <ul className="divide-y rounded-lg border">
        {invitations.data.map((invitation) => (
          <li key={invitation.id} className="flex flex-wrap items-center justify-between gap-3 px-4 py-3">
            <div className="min-w-0 space-y-1">
              <p className="truncate font-medium">{invitation.email}</p>
              <div className="flex flex-wrap items-center gap-2 text-sm text-muted-foreground">
                <Badge variant="neutral">{t(`account.roles.${invitation.role}`)}</Badge>
                {invitation.expired ? (
                  <Badge variant="warning">{t('staff.expired')}</Badge>
                ) : (
                  <span>{t('staff.validUntil', { date: date.format(new Date(invitation.expiresAt)) })}</span>
                )}
              </div>
            </div>
            <div className="flex gap-1">
              <Button variant="ghost" size="sm" disabled={resend.isPending} onClick={() => resend.mutate(invitation.id)}>
                <RotateCw aria-hidden />
                {t('staff.resend')}
                <span className="sr-only">: {invitation.email}</span>
              </Button>
              <Button variant="ghost" size="sm" disabled={cancel.isPending} onClick={() => cancel.mutate(invitation.id)}>
                <X aria-hidden />
                {t('common.cancel')}
                <span className="sr-only">: {invitation.email}</span>
              </Button>
            </div>
          </li>
        ))}
      </ul>
      {(resend.error ?? cancel.error) instanceof ApiError && <ErrorMessage error={resend.error ?? cancel.error} />}
    </section>
  );
}
