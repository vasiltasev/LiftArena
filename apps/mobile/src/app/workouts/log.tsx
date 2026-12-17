import { useTranslation } from 'react-i18next';
import { ActivityIndicator, Text } from 'react-native';
import { formatTime, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';
import { WorkoutLogger } from '@/training/WorkoutLogger';
import { useWorkout } from '@/training/logbook';

/** The workout I'm doing now (#184): continue it, or start one at my gym. My trainer can log into the same one. */
export default function LogWorkout() {
  const { t, i18n } = useTranslation();
  const { gym } = useSelectedGym();
  const { palette } = useTheme();
  const target = { kind: 'me' as const, gymId: gym?.id ?? '' };
  const { workout, start } = useWorkout(target);
  const zone = Intl.DateTimeFormat().resolvedOptions().timeZone;

  return (
    <Screen
      back
      title={t('mobile.workouts.title')}
      subtitle={workout.data ? t('mobile.workouts.startedAt', { time: formatTime(workout.data.startedAt, i18n.language as Language, zone) }) : undefined}
    >
      {workout.isPending && <ActivityIndicator color={palette['--brand-primary']} />}
      {workout.isError && <ErrorMessage error={workout.error} onRetry={() => void workout.refetch()} />}
      {workout.data && workout.data.trainingMode !== 'Solo' && (
        <Text className="font-inter text-sm text-muted-foreground">{t('mobile.workouts.withTrainer')}</Text>
      )}
      {workout.data ? (
        <WorkoutLogger target={target} workout={workout.data} />
      ) : (
        workout.isSuccess && (
          <>
            <Text className="font-inter text-base text-muted-foreground">{t('mobile.workouts.noOpen')}</Text>
            {start.isError && <ErrorMessage error={start.error} />}
            <Button loading={start.isPending} disabled={!gym} onPress={() => start.mutate()}>
              {t('mobile.workouts.start')}
            </Button>
          </>
        )
      )}
    </Screen>
  );
}
