import { router } from 'expo-router';
import { ChevronRight, Dumbbell, Scale } from 'lucide-react-native';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, TextInput, View } from 'react-native';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import {
  addMyBodyMeasurement,
  useGetMyBodyMeasurements,
  useGetMyExercises,
  useGetMyOpenWorkout,
  useGetMyWorkouts,
  type WorkoutSummary,
} from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { Segmented } from '@/components/Segmented';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';
import { Bars } from '@/training/Bars';
import { WorkoutCalendar } from '@/training/WorkoutCalendar';
import { inputClass, parseNumber } from '@/training/WorkoutLogger';
import { useWorkout } from '@/training/logbook';

type Tab = 'history' | 'progress' | 'body';

/**
 * Workouts tab (#184): start or continue today's workout, the history, progress per exercise (records and a chart),
 * and body weight. Workouts belong to the person, so the history includes other gyms too.
 */
export default function Workouts() {
  const { t } = useTranslation();
  const [tab, setTab] = useState<Tab>('history');

  return (
    <Screen title={t('mobile.tabs.workouts')}>
      <Segmented
        label={t('mobile.workouts.view')}
        value={tab}
        onChange={setTab}
        options={[
          { value: 'history', label: t('mobile.workouts.history') },
          { value: 'progress', label: t('mobile.workouts.progress') },
          { value: 'body', label: t('mobile.workouts.body') },
        ]}
      />
      {tab === 'history' && <History />}
      {tab === 'progress' && <Progress />}
      {tab === 'body' && <Body />}
    </Screen>
  );
}

function History() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { gym } = useSelectedGym();
  const { palette } = useTheme();
  const open = useGetMyOpenWorkout();
  const history = useGetMyWorkouts({ limit: 30 });
  const { start } = useWorkout({ kind: 'me', gymId: gym?.id ?? '' });
  const items = (history.data?.items ?? []).filter((w) => w.finishedAt);

  return (
    <View className="gap-4">
      {open.data ? (
        <Button onPress={() => router.push('/workouts/log')}>{t('mobile.workouts.continue')}</Button>
      ) : (
        <Button loading={start.isPending} disabled={!gym} onPress={() => start.mutate(undefined, { onSuccess: () => router.push('/workouts/log') })}>
          {t('mobile.workouts.start')}
        </Button>
      )}
      {start.isError && <ErrorMessage error={start.error} />}
      {history.isError && <ErrorMessage error={history.error} onRetry={() => void history.refetch()} />}
      {history.isSuccess && items.length === 0 && !open.data && (
        <View className="items-center gap-2 rounded-lg border border-border bg-surface p-6">
          <Dumbbell size={32} color={palette['--color-text-secondary']} />
          <Text className="font-inter-semibold text-lg text-foreground">{t('mobile.workouts.emptyTitle')}</Text>
          <Text className="text-center font-inter text-base text-muted-foreground">{t('mobile.workouts.emptyBody')}</Text>
        </View>
      )}
      {items.length > 0 && <WorkoutCalendar />}
      {items.length > 0 && (
        <View className="overflow-hidden rounded-lg border border-border bg-surface">
          {items.map((w) => (
            <HistoryRow key={w.id} workout={w} language={language} />
          ))}
        </View>
      )}
    </View>
  );
}

function HistoryRow({ workout, language }: { workout: WorkoutSummary; language: Language }) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  return (
    <Pressable
      accessibilityRole="button"
      onPress={() => router.push({ pathname: '/workouts/[id]', params: { id: workout.id } })}
      className="flex-row items-center gap-3 border-b border-border px-4 py-3"
    >
      <View className="flex-1">
        <Text className="font-inter-semibold text-base text-foreground">{formatDate(workout.date, language)}</Text>
        <Text className="font-inter text-sm text-muted-foreground" numberOfLines={1}>
          {[workout.exerciseNames.join(', '), t('mobile.workouts.sets', { count: workout.setCount }), t(`mobile.workouts.modes.${workout.trainingMode}`)]
            .filter(Boolean)
            .join(' · ')}
        </Text>
      </View>
      <ChevronRight size={20} color={palette['--color-text-secondary']} />
    </Pressable>
  );
}

function Progress() {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const exercises = useGetMyExercises({ includeArchived: true });

  return (
    <View className="gap-3">
      {exercises.isError && <ErrorMessage error={exercises.error} onRetry={() => void exercises.refetch()} />}
      {exercises.isSuccess && exercises.data.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.workouts.noExercises')}</Text>}
      {(exercises.data ?? []).length > 0 && (
        <View className="overflow-hidden rounded-lg border border-border bg-surface">
          {(exercises.data ?? []).map((e) => (
            <Pressable
              key={e.id}
              accessibilityRole="button"
              onPress={() => router.push({ pathname: '/workouts/exercise/[id]', params: { id: e.id } })}
              className="flex-row items-center gap-3 border-b border-border px-4 py-3"
            >
              <Text className={`flex-1 font-inter text-base ${e.archived ? 'text-muted-foreground' : 'text-foreground'}`}>
                {e.archived ? t('mobile.workouts.archivedName', { name: e.name }) : e.name}
              </Text>
              <ChevronRight size={20} color={palette['--color-text-secondary']} />
            </Pressable>
          ))}
        </View>
      )}
    </View>
  );
}

function Body() {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { palette } = useTheme();
  const client = useQueryClient();
  const list = useGetMyBodyMeasurements();
  const [weight, setWeight] = useState('');
  const [fat, setFat] = useState('');
  const add = useMutation({
    mutationFn: () =>
      addMyBodyMeasurement({ date: new Date().toLocaleDateString('sv-SE'), weightKg: parseNumber(weight) ?? 0, bodyFatPercent: parseNumber(fat), notes: null }),
    onSuccess: () => {
      setWeight('');
      setFat('');
      void client.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).includes('body-measurements') });
    },
  });
  const rows = list.data ?? [];
  const trend = [...rows].reverse().slice(-12);

  return (
    <View className="gap-4">
      {rows.length > 0 && (
        <View className="gap-2 rounded-lg border border-border bg-surface p-4">
          <View className="flex-row justify-between">
            <Text className="font-inter-medium text-sm text-muted-foreground">{t('mobile.workouts.bodyWeight')}</Text>
            <Text className="font-inter-semibold text-base text-foreground">{t('mobile.workouts.kg', { kg: rows[0]!.weightKg })}</Text>
          </View>
          <Bars values={trend.map((m) => m.weightKg)} label={t('mobile.workouts.bodyWeight')} />
        </View>
      )}
      <View className="gap-2">
        <View className="flex-row gap-2">
          <TextInput
            accessibilityLabel={t('mobile.workouts.weight')}
            placeholder={t('mobile.workouts.weight')}
            placeholderTextColor={palette['--color-text-secondary']}
            keyboardType="decimal-pad"
            value={weight}
            onChangeText={setWeight}
            className={`${inputClass} flex-1`}
          />
          <TextInput
            accessibilityLabel={t('mobile.workouts.bodyFat')}
            placeholder={t('mobile.workouts.bodyFat')}
            placeholderTextColor={palette['--color-text-secondary']}
            keyboardType="decimal-pad"
            value={fat}
            onChangeText={setFat}
            className={`${inputClass} flex-1`}
          />
        </View>
        {add.isError && <ErrorMessage error={add.error} />}
        <Button loading={add.isPending} disabled={parseNumber(weight) === null} onPress={() => add.mutate()}>
          {t('mobile.workouts.addWeight')}
        </Button>
      </View>
      {list.isError && <ErrorMessage error={list.error} onRetry={() => void list.refetch()} />}
      {rows.length > 0 && (
        <View className="overflow-hidden rounded-lg border border-border bg-surface">
          {rows.map((m) => (
            <View key={m.id} className="flex-row items-center gap-3 border-b border-border px-4 py-3">
              <Scale size={20} color={palette['--color-text-secondary']} />
              <View className="flex-1">
                <Text className="font-inter-semibold text-base text-foreground">{t('mobile.workouts.kg', { kg: m.weightKg })}</Text>
                <Text className="font-inter text-sm text-muted-foreground">
                  {formatDate(m.date, language)}
                  {m.bodyFatPercent != null ? ` · ${t('mobile.workouts.fatValue', { percent: m.bodyFatPercent })}` : ''}
                </Text>
              </View>
            </View>
          ))}
        </View>
      )}
    </View>
  );
}
