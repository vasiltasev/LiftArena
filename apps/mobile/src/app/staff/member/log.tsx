import { useLocalSearchParams } from 'expo-router';
import { useTranslation } from 'react-i18next';
import { ActivityIndicator, Text } from 'react-native';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';
import { WorkoutLogger } from '@/training/WorkoutLogger';
import { useWorkout } from '@/training/logbook';

/**
 * A trainer logging for one of their members (#184): the member's open workout (the same one the member sees), or a
 * new one. The trainer changes only the sets they entered; the API checks the assignment on every call.
 */
export default function TrainerLog() {
  const { t } = useTranslation();
  const { id, name } = useLocalSearchParams<{ id: string; name?: string }>();
  const { gym } = useSelectedGym();
  const { palette } = useTheme();
  const target = { kind: 'member' as const, gymId: gym?.id ?? '', gymUserId: id };
  const { workout, start } = useWorkout(target);

  return (
    <Screen back title={name ?? ' '} subtitle={t('mobile.workouts.title')}>
      {workout.isPending && <ActivityIndicator color={palette['--brand-primary']} />}
      {workout.isError && <ErrorMessage error={workout.error} onRetry={() => void workout.refetch()} />}
      {workout.data ? (
        <WorkoutLogger target={target} workout={workout.data} />
      ) : (
        workout.isSuccess && (
          <>
            <Text className="font-inter text-base text-muted-foreground">{t('mobile.workouts.memberNoOpen')}</Text>
            {start.isError && <ErrorMessage error={start.error} />}
            <Button loading={start.isPending} onPress={() => start.mutate()}>
              {t('mobile.workouts.startForMember')}
            </Button>
          </>
        )
      )}
    </Screen>
  );
}
