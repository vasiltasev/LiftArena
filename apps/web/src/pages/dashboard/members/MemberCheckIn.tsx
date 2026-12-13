import { useMutation, useQueryClient } from '@tanstack/react-query';
import { CircleAlert, CircleCheck, DoorOpen } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { toast } from 'sonner';
import { getGetMemberCheckInStatusQueryKey, resetMemberCheckInCredential, useGetMemberCheckInStatus } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { CheckInResultCard } from '@/pages/dashboard/front-desk/CheckInResultCard';
import { useDeskSetup } from '@/pages/dashboard/front-desk/deskLocation';
import { NoDeskLocation } from '@/pages/dashboard/front-desk/NoDeskLocation';
import { useDeskCheckIn } from '@/pages/dashboard/front-desk/Scanner';

/**
 * Check-in on the member detail (#43): would they get in here now (membership, waiver, payment, suspension, at a
 * glance), "Check in" by name for a dead phone, and "Reset QR code" for a lost one.
 */
export function MemberCheckIn({ gymUserId }: { gymUserId: string }) {
  const { t } = useTranslation();
  const queryClient = useQueryClient();
  const desk = useDeskSetup();
  const gymId = desk.gymId;
  const locationId = desk.location?.id ?? '';
  const params = { locationId, serviceId: desk.service?.id };
  const status = useGetMemberCheckInStatus(gymId, gymUserId, params, { query: { enabled: Boolean(locationId) } });
  const checkIn = useDeskCheckIn(gymId, desk.location?.id, desk.service?.id);
  const reset = useMutation({
    mutationFn: () => resetMemberCheckInCredential(gymId, gymUserId),
    onSuccess: () => toast.success(t('checkin.codeReset')),
  });

  return (
    <Card>
      <CardHeader>
        <CardTitle className="flex items-center gap-2">
          <DoorOpen aria-hidden className="size-4" />
          <h2 className="text-lg font-semibold">{t('members.checkIns')}</h2>
        </CardTitle>
      </CardHeader>
      <CardContent className="space-y-3 text-sm">
        {!desk.isPending && !desk.location && <NoDeskLocation gymHasOpenLocation={desk.gymHasOpenLocation} />}
        {desk.location && status.isPending && <Skeleton className="h-10 w-full" />}
        {status.data && (
          <p className={`flex items-center gap-2 ${status.data.canEnter ? 'text-success-text' : 'text-danger-text'}`}>
            {status.data.canEnter ? <CircleCheck aria-hidden className="size-4" /> : <CircleAlert aria-hidden className="size-4" />}
            {status.data.canEnter
              ? t('checkin.canEnterAt', { location: desk.location?.name })
              : t(`checkin.reasons.${status.data.denialReason ?? 'NoActiveMembership'}`)}
          </p>
        )}
        {status.data?.inGracePeriod && <p className="text-warning-text">{t('checkin.gracePeriod')}</p>}
        {checkIn.error && <ErrorMessage error={checkIn.error} />}
        {checkIn.result && <CheckInResultCard result={checkIn.result} />}
        <div className="flex flex-wrap gap-2">
          {desk.location && (
            <Button
              size="sm"
              disabled={checkIn.manual.isPending}
              onClick={() =>
                checkIn.manual.mutate(gymUserId, {
                  onSuccess: () => void queryClient.invalidateQueries({ queryKey: getGetMemberCheckInStatusQueryKey(gymId, gymUserId, params) }),
                })
              }
            >
              {t('checkin.checkIn')}
            </Button>
          )}
          <Button size="sm" variant="outline" disabled={reset.isPending} onClick={() => reset.mutate()}>
            {t('checkin.resetCode')}
          </Button>
        </div>
      </CardContent>
    </Card>
  );
}
