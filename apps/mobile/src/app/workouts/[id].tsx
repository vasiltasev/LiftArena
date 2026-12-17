import { useLocalSearchParams } from 'expo-router';
import { useTranslation } from 'react-i18next';
import { ActivityIndicator } from 'react-native';
import { formatDate, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';
import { WorkoutLogger } from '@/training/WorkoutLogger';
import { useWorkout } from '@/training/logbook';

/** One of my past workouts (#184). Still mine to correct: sets can be changed, added or deleted. */
export default function WorkoutDetail() {
  const { t, i18n } = useTranslation();
  const { id } = useLocalSearchParams<{ id: string }>();
  const { gym } = useSelectedGym();
  const { palette } = useTheme();
  const target = { kind: 'me' as const, gymId: gym?.id ?? '' };
  const { workout } = useWorkout(target, id);

  return (
    <Screen back title={workout.data ? formatDate(workout.data.date, i18n.language as Language) : t('mobile.workouts.title')}>
      {workout.isPending && <ActivityIndicator color={palette['--brand-primary']} />}
      {workout.isError && <ErrorMessage error={workout.error} onRetry={() => void workout.refetch()} />}
      {workout.data && <WorkoutLogger target={target} workout={workout.data} />}
    </Screen>
  );
}
