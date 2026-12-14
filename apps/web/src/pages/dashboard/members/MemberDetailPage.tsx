import { useMutation, useQueryClient } from '@tanstack/react-query';
import { ChevronLeft, History, UserRound } from 'lucide-react';
import { useState, type ReactNode } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useParams } from 'react-router';
import { getGetMemberQueryKey, getGetMembersQueryKey, updateMember, useGetMember, type MemberDetailResponse } from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { useGymAccess } from '@/gym/useGymAccess';
import { Memberships } from './Memberships';
import { MemberCheckIn } from './MemberCheckIn';
import { MemberRestrictions } from './MemberRestrictions';
import { MemberWaiver } from './MemberWaiver';

/**
 * One member (#29): who they are (with the photo the desk compares at check-in), how to reach their emergency contact,
 * staff notes, and suspend / reinstate for Owners and Managers. Plans, waiver and check-ins arrive with #32, #39, #41.
 */
export default function MemberDetailPage() {
  const { t } = useTranslation();
  const { gymUserId = '' } = useParams();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const member = useGetMember(gymId, gymUserId, { query: { enabled: Boolean(gymId) && access.can('Members.Read') } });

  return (
    <div className="mx-auto max-w-4xl space-y-6">
      <Link to="/dashboard/members" className="inline-flex items-center gap-1 text-sm text-muted-foreground hover:text-foreground">
        <ChevronLeft aria-hidden className="size-4" />
        {t('members.title')}
      </Link>
      {member.isError && <ErrorMessage error={member.error} onRetry={() => void member.refetch()} />}
      {member.isPending && <Skeleton className="h-80 w-full" />}
      {member.data && <Detail gymId={gymId} member={member.data} canEdit={access.can('Members.Edit')} canSell={access.can('Payments.Record')} canCheckIn={access.can('CheckIns.Scan')} canManageBookings={access.can('Bookings.Manage')} />}
    </div>
  );
}

function Detail({
  gymId,
  member,
  canEdit,
  canSell,
  canCheckIn,
  canManageBookings,
}: {
  gymId: string;
  member: MemberDetailResponse;
  canEdit: boolean;
  canSell: boolean;
  canCheckIn: boolean;
  canManageBookings: boolean;
}) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const profile = member.profile;
  const name = profile ? `${profile.firstName} ${profile.lastName}` : '—';
  const isStaff = member.roles.some((r) => r !== 'Member');

  return (
    <>
      <header className="flex flex-wrap items-center gap-4">
        <div className="flex size-20 items-center justify-center overflow-hidden rounded-full bg-muted">
          {profile?.photoUrl ? <img src={profile.photoUrl} alt={name} className="size-full object-cover" /> : <UserRound aria-hidden className="size-8 text-muted-foreground" />}
        </div>
        <div className="space-y-1">
          <h1 className="font-heading text-2xl font-bold">{name}</h1>
          <div className="flex flex-wrap gap-1">
            <Badge variant={member.status === 'Active' ? 'success' : 'warning'}>{t(`members.statuses.${member.status}`)}</Badge>
            {member.roles.map((role) => (
              <Badge key={role} variant="neutral">
                {t(`account.roles.${role}`)}
              </Badge>
            ))}
          </div>
        </div>
      </header>

      <div className="grid gap-6 md:grid-cols-2">
        <Card>
          <CardHeader>
            <CardTitle>
              <h2 className="text-lg font-semibold">{t('members.contact')}</h2>
            </CardTitle>
          </CardHeader>
          <CardContent>
            <dl className="grid gap-3 text-sm">
              <Item label={t('auth.email')}>{profile?.email}</Item>
              <Item label={t('auth.phone')}>{profile?.phoneNumber}</Item>
              <Item label={t('auth.dateOfBirth')}>{profile ? formatDate(profile.dateOfBirth, language) : '—'}</Item>
              <Item label={t('members.joined')}>{formatDate(member.joinedAt.slice(0, 10), language)}</Item>
              <Item label={t('auth.emergencyContact')}>
                {profile?.emergencyContactName ? `${profile.emergencyContactName}, ${profile.emergencyContactPhone}` : t('members.noEmergencyContact')}
              </Item>
            </dl>
          </CardContent>
        </Card>
        <Notes gymId={gymId} member={member} canEdit={canEdit} />
      </div>

      {canManageBookings && <MemberRestrictions gymId={gymId} gymUserId={member.gymUserId} />}
      <Memberships gymId={gymId} gymUserId={member.gymUserId} canSell={canSell} />

      <div className="grid gap-4 md:grid-cols-2">
        <MemberWaiver gymId={gymId} gymUserId={member.gymUserId} />
        {canCheckIn ? <MemberCheckIn gymUserId={member.gymUserId} /> : <Later icon={<History />} title={t('members.checkIns')} />}
      </div>

      {canEdit && (isStaff ? <p className="text-sm text-muted-foreground">{t('members.staffHint')}</p> : <Suspension gymId={gymId} member={member} name={name} />)}
    </>
  );
}

function Item({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div>
      <dt className="text-muted-foreground">{label}</dt>
      <dd className="font-medium break-words">{children ?? '—'}</dd>
    </div>
  );
}

function Later({ icon, title }: { icon: ReactNode; title: string }) {
  const { t } = useTranslation();
  return (
    <div className="flex items-start gap-3 rounded-lg border border-dashed p-4 text-sm text-muted-foreground">
      <span className="mt-0.5 [&_svg]:size-4">{icon}</span>
      <div>
        <p className="font-medium text-foreground">{title}</p>
        <p>{t('setup.status.ComingSoon')}</p>
      </div>
    </div>
  );
}

function useSave(gymId: string, gymUserId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    // PATCH: null = unchanged.
    mutationFn: (body: { notes?: string; status?: string }) => updateMember(gymId, gymUserId, { notes: body.notes ?? null, status: body.status ?? null }),
    meta: { handlesErrors: true },
    onSuccess: (updated) => {
      queryClient.setQueryData(getGetMemberQueryKey(gymId, gymUserId), updated);
      void queryClient.invalidateQueries({ queryKey: getGetMembersQueryKey(gymId) });
    },
  });
}

function Notes({ gymId, member, canEdit }: { gymId: string; member: MemberDetailResponse; canEdit: boolean }) {
  const { t } = useTranslation();
  const [notes, setNotes] = useState(member.notes ?? '');
  const save = useSave(gymId, member.gymUserId);
  return (
    <Card>
      <CardHeader className="space-y-1">
        <CardTitle>
          <h2 className="text-lg font-semibold">{t('members.notes')}</h2>
        </CardTitle>
        <p className="text-sm text-muted-foreground">{t('members.notesHint')}</p>
      </CardHeader>
      <CardContent className="space-y-3">
        {canEdit ? (
          <>
            <textarea
              aria-label={t('members.notes')}
              value={notes}
              maxLength={2000}
              rows={5}
              onChange={(e) => setNotes(e.target.value)}
              className="w-full rounded-md border border-input bg-transparent p-3 text-sm outline-none focus-visible:border-ring focus-visible:ring-[3px] focus-visible:ring-ring/50"
            />
            {save.isError && <ErrorMessage error={save.error} />}
            <Button size="sm" disabled={save.isPending || notes === (member.notes ?? '')} onClick={() => save.mutate({ notes })}>
              {t('common.save')}
            </Button>
          </>
        ) : (
          <p className="whitespace-pre-wrap text-sm">{member.notes ?? t('members.noNotes')}</p>
        )}
      </CardContent>
    </Card>
  );
}

/** Suspend / reinstate, confirmed by naming the action (DESIGN.md: destructive confirmations say what they do). */
function Suspension({ gymId, member, name }: { gymId: string; member: MemberDetailResponse; name: string }) {
  const { t } = useTranslation();
  const [confirming, setConfirming] = useState(false);
  const save = useSave(gymId, member.gymUserId);
  const suspended = member.status === 'Suspended';

  if (suspended) {
    return (
      <div className="flex flex-wrap items-center gap-3 rounded-lg border p-4">
        <p className="flex-1 text-sm">{t('members.suspendedHint')}</p>
        <Button variant="outline" disabled={save.isPending} onClick={() => save.mutate({ status: 'Active' })}>
          {t('members.reinstate')}
        </Button>
      </div>
    );
  }
  return (
    <div className="space-y-3 rounded-lg border border-danger p-4">
      <p className="text-sm">{t('members.suspendHint')}</p>
      {save.isError && <ErrorMessage error={save.error} />}
      {confirming ? (
        <div className="flex flex-wrap gap-2">
          <Button
            variant="destructive"
            disabled={save.isPending}
            onClick={() => save.mutate({ status: 'Suspended' }, { onSuccess: () => setConfirming(false) })}
          >
            {t('members.suspendAction', { name })}
          </Button>
          <Button variant="ghost" onClick={() => setConfirming(false)}>
            {t('common.cancel')}
          </Button>
        </div>
      ) : (
        <Button variant="destructive" onClick={() => setConfirming(true)}>
          {t('members.suspend')}
        </Button>
      )}
    </div>
  );
}
