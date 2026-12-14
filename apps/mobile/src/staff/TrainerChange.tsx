import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, View } from 'react-native';
import {
  cancelTrainerChange,
  getGetMyPlansQueryKey,
  scheduleTrainerChange,
  useGetTrainers,
  type MemberPlanResponse,
} from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { zonedDate } from '@/schedule/days';

/**
 * Change trainer at renewal (#130, flow 9): a semi-personal member picks another trainer, who takes over when the plan
 * renews; until then they stay with their trainer and can change their mind. Trainers without room on that day are
 * shown but can't be chosen.
 */
export function TrainerChange({ plan, zone }: { plan: MemberPlanResponse; zone: string }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const queryClient = useQueryClient();
  const [choosing, setChoosing] = useState(false);
  const renewal = zonedDate(plan.currentPeriodEnd, zone);
  const trainers = useGetTrainers(gymId, { availableOn: renewal }, { query: { enabled: choosing } });
  const replace = (updated: MemberPlanResponse) => {
    queryClient.setQueryData<MemberPlanResponse[]>(getGetMyPlansQueryKey(gymId), (old) => old?.map((p) => (p.id === updated.id ? updated : p)));
    setChoosing(false);
  };
  const schedule = useMutation({
    mutationFn: (trainerGymUserId: string) => scheduleTrainerChange(gymId, plan.id, { trainerGymUserId }),
    meta: { handlesErrors: true },
    onSuccess: replace,
  });
  const keep = useMutation({ mutationFn: () => cancelTrainerChange(gymId, plan.id), meta: { handlesErrors: true }, onSuccess: replace });
  const renewing = plan.billingType === 'Recurring' && !plan.cancelAtPeriodEnd && (plan.status === 'Active' || plan.status === 'Frozen' || plan.status === 'PastDue');
  const date = formatDate(renewal, language);

  if (plan.nextTrainerGymUserId && plan.trainerChangesAt) {
    return (
      <View className="gap-2 rounded-lg bg-info-subtle p-3">
        <Text className="font-inter text-sm text-info-text">{t('mobile.trainerChange.planned', { name: plan.nextTrainerName ?? '', date: formatDate(zonedDate(plan.trainerChangesAt, zone), language) })}</Text>
        <Pressable accessibilityRole="button" disabled={keep.isPending} onPress={() => keep.mutate()} className="self-start rounded-full border border-strong px-4 py-2">
          <Text className="font-inter-medium text-sm text-foreground">{t('mobile.trainerChange.keep', { name: plan.trainerName ?? '' })}</Text>
        </Pressable>
        {keep.isError && <ErrorMessage error={keep.error} />}
      </View>
    );
  }

  if (!renewing) return null;

  return (
    <View className="gap-2">
      {!choosing ? (
        <Pressable accessibilityRole="button" onPress={() => setChoosing(true)} className="self-start rounded-full border border-strong px-4 py-2">
          <Text className="font-inter-medium text-sm text-foreground">{t('mobile.trainerChange.start')}</Text>
        </Pressable>
      ) : (
        <View className="gap-2">
          <Text className="font-inter text-sm text-muted-foreground">{t('mobile.trainerChange.hint', { name: plan.trainerName ?? '', date })}</Text>
          {trainers.isError && <ErrorMessage error={trainers.error} onRetry={() => void trainers.refetch()} />}
          {trainers.data
            ?.filter((x) => x.gymUserId !== plan.trainerGymUserId)
            .map((x) => {
              const name = `${x.firstName} ${x.lastName}`.trim();
              return (
                <Pressable
                  key={x.gymUserId}
                  accessibilityRole="button"
                  accessibilityState={{ disabled: !x.available || schedule.isPending }}
                  disabled={!x.available || schedule.isPending}
                  onPress={() => schedule.mutate(x.gymUserId)}
                  className={`rounded-lg border border-border bg-surface p-3 ${x.available ? '' : 'opacity-50'}`}
                >
                  <Text className="font-inter-semibold text-base text-foreground">{name}</Text>
                  <Text className="font-inter text-sm text-muted-foreground">{x.available ? t('mobile.trainerChange.from', { date }) : t('mobile.trainerChange.full')}</Text>
                </Pressable>
              );
            })}
          <Pressable accessibilityRole="button" onPress={() => setChoosing(false)} className="self-start px-1 py-2">
            <Text className="font-inter-medium text-sm text-muted-foreground">{t('common.cancel')}</Text>
          </Pressable>
          {schedule.isError && <ErrorMessage error={schedule.error} />}
        </View>
      )}
    </View>
  );
}
