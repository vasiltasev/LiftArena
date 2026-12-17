import { useMutation, useQueryClient } from '@tanstack/react-query';
import { router, useLocalSearchParams } from 'expo-router';
import { Trophy } from 'lucide-react-native';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { ActivityIndicator, Text, TextInput, View } from 'react-native';
import { archiveMyExercise, renameMyExercise, restoreMyExercise, useGetMyExerciseProgress, useGetMyExercises } from '@liftarena/shared/api';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useTheme } from '@/theme/ThemeProvider';
import { Bars } from '@/training/Bars';
import { inputClass } from '@/training/WorkoutLogger';

/**
 * One exercise of my list (#184): personal records (heaviest weight, estimated one-rep max), calculated from my sets,
 * the best set of each workout as a chart, and renaming (history kept) or archiving (hidden from the picker).
 */
export default function ExerciseProgress() {
  const { t } = useTranslation();
  const { id } = useLocalSearchParams<{ id: string }>();
  const { palette } = useTheme();
  const client = useQueryClient();
  const progress = useGetMyExerciseProgress(id);
  const archived = useGetMyExercises({ includeArchived: true }).data?.find((e) => e.id === id)?.archived ?? false;
  const [name, setName] = useState<string | null>(null);
  const refresh = () => void client.invalidateQueries({ predicate: (q) => /exercise|workout/.test(String(q.queryKey[0])) });
  const rename = useMutation({ mutationFn: (value: string) => renameMyExercise(id, { name: value }), onSuccess: () => (setName(null), refresh()) });
  const archive = useMutation({
    mutationFn: () => (archived ? restoreMyExercise(id) : archiveMyExercise(id)),
    onSuccess: () => (refresh(), archived ? undefined : router.back()),
  });
  const data = progress.data;

  return (
    <Screen back title={data?.name ?? ' '}>
      {progress.isPending && <ActivityIndicator color={palette['--brand-primary']} />}
      {progress.isError && <ErrorMessage error={progress.error} onRetry={() => void progress.refetch()} />}
      {data && (
        <>
          <View className="flex-row gap-3">
            <Record label={t('mobile.workouts.heaviest')} value={data.heaviestKg} />
            <Record label={t('mobile.workouts.oneRepMax')} value={data.estimatedOneRepMaxKg} />
          </View>
          {data.points.length > 0 ? (
            <View className="gap-2 rounded-lg border border-border bg-surface p-4">
              <Text className="font-inter-medium text-sm text-muted-foreground">{t('mobile.workouts.bestPerWorkout')}</Text>
              <Bars values={data.points.slice(-12).map((p) => p.estimatedOneRepMaxKg)} label={t('mobile.workouts.oneRepMax')} />
              <Text className="font-inter text-xs text-muted-foreground">{t('mobile.workouts.recordsCalculated')}</Text>
            </View>
          ) : (
            <Text className="font-inter text-base text-muted-foreground">{t('mobile.workouts.noSetsYet')}</Text>
          )}
          {name === null ? (
            <Button variant="outline" onPress={() => setName(data.name)}>
              {t('mobile.workouts.rename')}
            </Button>
          ) : (
            <View className="gap-2">
              <TextInput accessibilityLabel={t('mobile.workouts.newName')} value={name} onChangeText={setName} className={inputClass} autoFocus />
              {rename.isError && <ErrorMessage error={rename.error} />}
              <Button loading={rename.isPending} disabled={name.trim() === ''} onPress={() => rename.mutate(name)}>
                {t('common.save')}
              </Button>
            </View>
          )}
          {archive.isError && <ErrorMessage error={archive.error} />}
          <Button variant="outline" loading={archive.isPending} onPress={() => archive.mutate()}>
            {archived ? t('mobile.workouts.restore') : t('mobile.workouts.archive')}
          </Button>
        </>
      )}
    </Screen>
  );
}

function Record({ label, value }: { label: string; value: number | null }) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  return (
    <View className="flex-1 gap-1 rounded-lg border border-border bg-surface p-4">
      <Trophy size={20} color={palette['--color-status-warning-text']} />
      <Text className="font-inter text-sm text-muted-foreground">{label}</Text>
      <Text className="font-inter-semibold text-xl text-foreground">{value == null ? '—' : t('mobile.workouts.kg', { kg: value })}</Text>
    </View>
  );
}
