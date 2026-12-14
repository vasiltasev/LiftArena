import { initPaymentSheet, initStripe, presentPaymentSheet } from '@stripe/stripe-react-native';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useLocalSearchParams } from 'expo-router';
import { CircleAlert, CircleCheck, Snowflake } from 'lucide-react-native';
import { useState } from 'react';
import { useForm } from 'react-hook-form';
import { useTranslation } from 'react-i18next';
import { Text, TextInput, View } from 'react-native';
import {
  cancelMemberPlan,
  freezeMemberPlan,
  getGetMyPlansQueryKey,
  useGetLocations,
  undoCancelMemberPlan,
  unfreezeMemberPlan,
  updateMyPaymentMethod,
  useGetMyPlans,
  type MemberPlanResponse,
} from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/Button';
import { DateField } from '@/components/DateField';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Notice, Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { TrainerChange } from '@/staff/TrainerChange';
import { TrainerHours } from '@/staff/TrainerHours';
import { useTheme } from '@/theme/ThemeProvider';

type Panel = 'none' | 'cancel' | 'freeze';

const day = (instant: string) => instant.slice(0, 10);

/**
 * My membership (#36, flow 7): one plan with what's left, and what the member can do with it: cancel at the end of the
 * paid period (or keep it after all), freeze for some days, and give a new card for card plans. Every rule (commitment,
 * freeze limits, dates) is the server's; the screen shows its answers and hides actions that can't apply.
 */
export default function MyMembership() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { palette } = useTheme();
  const queryClient = useQueryClient();
  const { id } = useLocalSearchParams<{ id: string }>();
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const plans = useGetMyPlans(gymId, { query: { enabled: Boolean(gym) } });
  const plan = plans.data?.find((p) => p.id === id);
  const zone = useGetLocations(gymId, { query: { enabled: Boolean(gym) } }).data?.find((l) => l.isActive)?.timeZone ?? 'Europe/Skopje';
  const [panel, setPanel] = useState<Panel>('none');
  const [reason, setReason] = useState('');
  const [cardSaved, setCardSaved] = useState(false);
  const [sheetError, setSheetError] = useState<string | null>(null);
  const freezeForm = useForm<{ startsOn: string; endsOn: string }>({ defaultValues: { startsOn: '', endsOn: '' } });

  /** The server answers every action with the updated plan: put it into the cache Home also reads. */
  const replace = (updated: MemberPlanResponse) => {
    queryClient.setQueryData<MemberPlanResponse[]>(getGetMyPlansQueryKey(gymId), (old) => old?.map((p) => (p.id === updated.id ? updated : p)));
    setPanel('none');
  };

  const cancel = useMutation({
    mutationFn: () => cancelMemberPlan(gymId, id, { reason: reason.trim() || null }),
    meta: { handlesErrors: true },
    onSuccess: replace,
  });
  const keep = useMutation({ mutationFn: () => undoCancelMemberPlan(gymId, id), meta: { handlesErrors: true }, onSuccess: replace });
  const freeze = useMutation({
    mutationFn: (dates: { startsOn: string; endsOn: string }) => freezeMemberPlan(gymId, id, { ...dates, reason: null }),
    meta: { handlesErrors: true },
    onSuccess: replace,
  });
  const unfreeze = useMutation({
    mutationFn: (freezeId: string) => unfreezeMemberPlan(gymId, id, freezeId),
    meta: { handlesErrors: true },
    onSuccess: replace,
  });

  // A new card: Stripe's Payment Sheet in setup mode saves it; Stripe's webhook then switches the plans to it.
  const updateCard = useMutation({
    mutationFn: async () => {
      setSheetError(null);
      setCardSaved(false);
      const setup = await updateMyPaymentMethod(gymId);
      await initStripe({ publishableKey: setup.publishableKey, stripeAccountId: setup.stripeAccountRef, urlScheme: 'liftarena' });
      const init = await initPaymentSheet({
        setupIntentClientSecret: setup.clientSecret,
        merchantDisplayName: gym?.name ?? 'LiftArena',
        returnURL: 'liftarena://stripe-redirect',
      });
      if (init.error) throw new Error(init.error.message);
      const presented = await presentPaymentSheet();
      if (presented.error) {
        if (presented.error.code !== 'Canceled') setSheetError(presented.error.message);
        return false;
      }
      return true;
    },
    meta: { handlesErrors: true },
    onSuccess: (saved) => setCardSaved(saved),
  });

  if (!plan) {
    return (
      <Screen back title={t('mobile.membership.title')}>
        {plans.isError && <ErrorMessage error={plans.error} onRetry={() => void plans.refetch()} />}
      </Screen>
    );
  }

  const running = plan.status === 'Active' || plan.status === 'PastDue' || plan.status === 'Frozen';
  const recurring = plan.billingType === 'Recurring';
  const endDate = formatDate(day(plan.currentPeriodEnd), language);
  const committed = Boolean(plan.commitmentEndsAt && plan.commitmentEndsAt > plan.currentPeriodEnd && !plan.commitmentOverridden);
  const canCancel = running && recurring && !plan.cancelAtPeriodEnd && !committed;
  const canFreeze = running && recurring && plan.status !== 'PastDue' && !plan.cancelAtPeriodEnd && !plan.freeze && plan.maxFreezeDaysPerYear > 0;
  const error = cancel.error ?? keep.error ?? freeze.error ?? unfreeze.error ?? updateCard.error;

  return (
    <Screen back title={plan.planName} subtitle={gym?.name}>
      <View className="gap-2 rounded-xl border border-border bg-surface p-4">
        <Text
          className={`self-start rounded-full px-2 py-0.5 font-inter-medium text-xs ${plan.status === 'Active' ? 'bg-success-subtle text-success-text' : 'bg-warning-subtle text-warning-text'}`}
        >
          {t(`desk.statuses.${plan.status}`)}
        </Text>
        <Text className="font-inter text-base text-foreground">
          {!running
            ? t('desk.endedOn', { date: endDate })
            : plan.cancelAtPeriodEnd
              ? t('mobile.myPlan.endsOn', { date: endDate })
              : recurring
                ? t('mobile.myPlan.renewsOn', { date: endDate })
                : t('desk.validUntil', { date: endDate })}
        </Text>
        {plan.trainerName && <Text className="font-inter text-sm text-foreground">{t('mobile.myPlan.trainer', { name: plan.trainerName })}</Text>}
        {plan.trainerGymUserId && <TrainerHours trainerGymUserId={plan.trainerGymUserId} />}
        {plan.trainerGymUserId && <TrainerChange plan={plan} zone={zone} />}
        {committed && plan.commitmentEndsAt && (
          <Text className="font-inter text-sm text-muted-foreground">{t('mobile.myPlan.commitment', { date: formatDate(day(plan.commitmentEndsAt), language) })}</Text>
        )}
        {plan.allowances
          .filter((a) => a.remaining !== null && a.remaining !== undefined)
          .map((a) => (
            <Text key={a.serviceId} className="font-inter text-sm text-foreground">
              {a.serviceName}: {t('mobile.membership.left', { count: a.remaining ?? 0, total: a.quantity ?? 0 })}
            </Text>
          ))}
      </View>

      {plan.status === 'PastDue' && (
        <View accessibilityRole="alert" className="flex-row items-start gap-3 rounded-lg bg-warning-subtle p-4">
          <CircleAlert size={20} color={palette['--color-status-warning-text']} />
          <Text className="flex-1 font-inter text-base text-warning-text">{t(plan.paidByCard ? 'mobile.myPlan.overdueCard' : 'mobile.myPlan.overdueDesk')}</Text>
        </View>
      )}

      {plan.freeze && (
        <View className="gap-3 rounded-lg bg-info-subtle p-4">
          <View className="flex-row items-start gap-3">
            <Snowflake size={20} color={palette['--color-status-info-text']} />
            <Text className="flex-1 font-inter text-base text-info-text">
              {t('mobile.myPlan.frozen', { from: formatDate(plan.freeze.startsOn, language), to: formatDate(plan.freeze.endsOn, language) })}
            </Text>
          </View>
          <Button variant="outline" onPress={() => unfreeze.mutate(plan.freeze!.id)} loading={unfreeze.isPending}>
            {t(plan.status === 'Frozen' ? 'mobile.myPlan.endFreeze' : 'mobile.myPlan.removeFreeze')}
          </Button>
        </View>
      )}

      {error && <ErrorMessage error={error} />}
      {sheetError && (
        <Text accessibilityRole="alert" className="font-inter text-base text-danger-text">
          {sheetError}
        </Text>
      )}
      {cardSaved && <Notice icon={<CircleCheck size={20} color={palette['--color-status-success-text']} />} text={t('mobile.myPlan.cardSaved')} />}

      {plan.cancelAtPeriodEnd && running && (
        <Button onPress={() => keep.mutate()} loading={keep.isPending}>
          {t('mobile.myPlan.keep')}
        </Button>
      )}

      {canFreeze && panel !== 'freeze' && (
        <Button variant="outline" onPress={() => setPanel('freeze')}>
          {t('mobile.myPlan.freeze')}
        </Button>
      )}
      {panel === 'freeze' && (
        <View className="gap-3 rounded-xl border border-border bg-surface p-4">
          <Text accessibilityRole="header" className="font-inter-semibold text-lg text-foreground">
            {t('mobile.myPlan.freezeTitle')}
          </Text>
          <Text className="font-inter text-sm text-muted-foreground">{t('mobile.myPlan.freezeHint', { count: plan.freezeDaysLeft })}</Text>
          <DateField control={freezeForm.control} name="startsOn" label={t('mobile.myPlan.freezeFrom')} />
          <DateField control={freezeForm.control} name="endsOn" label={t('mobile.myPlan.freezeTo')} />
          <Button onPress={freezeForm.handleSubmit((dates) => freeze.mutate(dates))} loading={freeze.isPending}>
            {t('mobile.myPlan.freezeConfirm')}
          </Button>
          <Button variant="outline" onPress={() => setPanel('none')}>
            {t('common.cancel')}
          </Button>
        </View>
      )}

      {plan.paidByCard && running && (
        <Button variant="outline" onPress={() => updateCard.mutate()} loading={updateCard.isPending}>
          {t('mobile.myPlan.updateCard')}
        </Button>
      )}

      {canCancel && panel !== 'cancel' && (
        <Button variant="destructive" onPress={() => setPanel('cancel')}>
          {t('mobile.myPlan.cancel')}
        </Button>
      )}
      {panel === 'cancel' && (
        <View className="gap-3 rounded-xl border border-border bg-surface p-4">
          <Text accessibilityRole="header" className="font-inter-semibold text-lg text-foreground">
            {t('mobile.myPlan.cancelTitle')}
          </Text>
          <Text className="font-inter text-base text-foreground">{t('mobile.myPlan.cancelBody', { date: endDate })}</Text>
          <TextInput
            accessibilityLabel={t('mobile.myPlan.reason')}
            placeholder={t('mobile.myPlan.reason')}
            placeholderTextColor={palette['--color-text-muted']}
            value={reason}
            onChangeText={setReason}
            maxLength={500}
            className="min-h-12 rounded-md border border-strong bg-surface px-3 font-inter text-base text-foreground"
          />
          <Button variant="destructive" onPress={() => cancel.mutate()} loading={cancel.isPending}>
            {t('mobile.myPlan.cancelConfirm', { date: endDate })}
          </Button>
          <Button variant="outline" onPress={() => setPanel('none')}>
            {t('mobile.myPlan.keep')}
          </Button>
        </View>
      )}
    </Screen>
  );
}
