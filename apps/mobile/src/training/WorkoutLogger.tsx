import { Lock, Pencil, Plus } from 'lucide-react-native';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Pressable, Text, TextInput, View } from 'react-native';
import type { SetResponse, WorkoutExerciseResponse, WorkoutResponse } from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { Button } from '@/components/Button';
import { ErrorMessage } from '@/components/ErrorMessage';
import { useTheme } from '@/theme/ThemeProvider';
import { describeSets, useExercises, useWorkout, type LogbookTarget } from './logbook';

export const inputClass = 'min-h-12 rounded-md border border-strong bg-surface px-3 font-inter text-base text-foreground';

/** "62,5" or "62.5" → 62.5; empty → null. */
export const parseNumber = (text: string): number | null => {
  const value = Number(text.replace(',', '.').trim());
  return text.trim() === '' || Number.isNaN(value) ? null : value;
};

const kg = (n: number) => String(Number(n.toFixed(3)));

/**
 * Logging a workout (#184, flow 10): the exercises with their sets, last time's sets as a hint, "+ Add set" that copies
 * the previous set when nothing is typed, adding exercises by typing (from the person's own list, or created on the
 * spot), and Finish. The member and their trainer see the same workout; each set says who entered it, and a trainer can
 * change only their own.
 */
export function WorkoutLogger({ target, workout, editable = true }: { target: LogbookTarget; workout: WorkoutResponse; editable?: boolean }) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const actions = useWorkout(target, workout.finishedAt ? workout.id : undefined);
  const [picking, setPicking] = useState(false);
  const failed = [actions.addSet, actions.changeSet, actions.deleteSet, actions.addExercise, actions.finish].find((m) => m.isError);
  const canWrite = editable && (target.kind === 'me' || !workout.finishedAt);

  return (
    <View className="gap-4">
      {failed && <ErrorMessage error={failed.error} />}
      {workout.exercises.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.workouts.noExercisesYet')}</Text>}
      {workout.exercises.map((item) => (
        <ExerciseCard key={item.id} target={target} workout={workout} item={item} canWrite={canWrite} />
      ))}
      {target.kind === 'member' && (
        <View className="flex-row items-start gap-2">
          <Lock size={18} color={palette['--color-text-secondary']} />
          <Text className="flex-1 font-inter text-sm text-muted-foreground">{t('mobile.workouts.trainerNote')}</Text>
        </View>
      )}
      {canWrite &&
        (picking ? (
          <ExercisePicker target={target} workout={workout} onDone={() => setPicking(false)} />
        ) : (
          <Button variant="outline" onPress={() => setPicking(true)}>
            {`+ ${t('mobile.workouts.addExercise')}`}
          </Button>
        ))}
      {!workout.finishedAt && editable && (
        <Button loading={actions.finish.isPending} onPress={() => actions.finish.mutate(workout.id)}>
          {t('mobile.workouts.finish')}
        </Button>
      )}
    </View>
  );
}

function ExerciseCard({ target, workout, item, canWrite }: { target: LogbookTarget; workout: WorkoutResponse; item: WorkoutExerciseResponse; canWrite: boolean }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const { palette } = useTheme();
  const actions = useWorkout(target, workout.finishedAt ? workout.id : undefined);
  const [reps, setReps] = useState('');
  const [weight, setWeight] = useState('');
  const [editing, setEditing] = useState<string | null>(null);
  const at = (r: number, w: string) => t('mobile.workouts.repsAt', { reps: r, kg: w });

  const add = () => {
    const set = { reps: parseNumber(reps), weightKg: parseNumber(weight) };
    actions.addSet.mutate({ itemId: item.id, set }, { onSuccess: () => (setReps(''), setWeight('')) });
  };

  return (
    <View className="gap-3 rounded-lg border border-border bg-surface p-4">
      <Text className="font-inter-semibold text-base text-foreground">{item.name}</Text>
      {item.lastTime.length > 0 && item.lastTimeDate && (
        <Text className="font-inter text-sm text-muted-foreground">
          {t('mobile.workouts.lastTime', { date: formatDate(item.lastTimeDate, language), sets: describeSets(item.lastTime, at) })}
        </Text>
      )}
      {item.sets.map((set) =>
        editing === set.id ? (
          <SetEditor key={set.id} target={target} workout={workout} set={set} onDone={() => setEditing(null)} />
        ) : (
          <Pressable
            key={set.id}
            accessibilityRole={set.canEdit && canWrite ? 'button' : undefined}
            accessibilityLabel={t('mobile.workouts.setLabel', { number: set.setNumber, sets: at(set.reps, kg(set.weightKg)) })}
            disabled={!set.canEdit || !canWrite}
            onPress={() => setEditing(set.id)}
            className="flex-row items-center gap-3"
          >
            <Text className="w-6 font-inter-medium text-sm text-muted-foreground">{set.setNumber}</Text>
            <Text className="flex-1 font-inter text-base text-foreground">{at(set.reps, kg(set.weightKg))}</Text>
            {by(set, workout, target, t) && <Text className="font-inter text-sm text-muted-foreground">{by(set, workout, target, t)}</Text>}
            {set.canEdit && canWrite ? (
              <Pencil size={16} color={palette['--color-text-secondary']} />
            ) : (
              <Lock size={16} color={palette['--color-text-secondary']} />
            )}
          </Pressable>
        ),
      )}
      {canWrite && (
        <View className="flex-row items-center gap-2">
          <TextInput
            accessibilityLabel={t('mobile.workouts.reps')}
            placeholder={t('mobile.workouts.reps')}
            placeholderTextColor={palette['--color-text-secondary']}
            keyboardType="number-pad"
            value={reps}
            onChangeText={setReps}
            className={`${inputClass} flex-1`}
          />
          <TextInput
            accessibilityLabel={t('mobile.workouts.weight')}
            placeholder={t('mobile.workouts.weight')}
            placeholderTextColor={palette['--color-text-secondary']}
            keyboardType="decimal-pad"
            value={weight}
            onChangeText={setWeight}
            className={`${inputClass} flex-1`}
          />
          <Pressable
            accessibilityRole="button"
            accessibilityLabel={t('mobile.workouts.addSetTo', { exercise: item.name })}
            onPress={add}
            disabled={actions.addSet.isPending}
            className="h-12 w-12 items-center justify-center rounded-md bg-primary"
          >
            <Plus size={22} color={palette['--brand-on-primary']} />
          </Pressable>
        </View>
      )}
      {canWrite && item.sets.length > 0 && <Text className="font-inter text-xs text-muted-foreground">{t('mobile.workouts.copyHint')}</Text>}
    </View>
  );
}

/** Who entered a set, when it isn't obvious: the trainer sees "you" on their own sets, the member sees the trainer's name. */
function by(set: SetResponse, workout: WorkoutResponse, target: LogbookTarget, t: (key: string) => string): string | null {
  if (target.kind === 'member') return set.canEdit ? t('mobile.workouts.you') : set.loggedByName || null;
  return set.loggedByUserId !== workout.userId ? set.loggedByName || null : null;
}

function SetEditor({ target, workout, set, onDone }: { target: LogbookTarget; workout: WorkoutResponse; set: SetResponse; onDone: () => void }) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const actions = useWorkout(target, workout.finishedAt ? workout.id : undefined);
  const [reps, setReps] = useState(String(set.reps));
  const [weight, setWeight] = useState(kg(set.weightKg));

  return (
    <View className="gap-2 rounded-md bg-muted p-3">
      <Text className="font-inter-medium text-sm text-foreground">{t('mobile.workouts.editSet', { number: set.setNumber })}</Text>
      <View className="flex-row gap-2">
        <TextInput accessibilityLabel={t('mobile.workouts.reps')} keyboardType="number-pad" value={reps} onChangeText={setReps} className={`${inputClass} flex-1`} placeholderTextColor={palette['--color-text-secondary']} />
        <TextInput accessibilityLabel={t('mobile.workouts.weight')} keyboardType="decimal-pad" value={weight} onChangeText={setWeight} className={`${inputClass} flex-1`} placeholderTextColor={palette['--color-text-secondary']} />
      </View>
      <View className="flex-row gap-2">
        <View className="flex-1">
          <Button variant="destructive" loading={actions.deleteSet.isPending} onPress={() => actions.deleteSet.mutate(set.id, { onSuccess: onDone })}>
            {t('mobile.workouts.deleteSet')}
          </Button>
        </View>
        <View className="flex-1">
          <Button
            loading={actions.changeSet.isPending}
            onPress={() => actions.changeSet.mutate({ setId: set.id, set: { reps: parseNumber(reps), weightKg: parseNumber(weight) } }, { onSuccess: onDone })}
          >
            {t('common.save')}
          </Button>
        </View>
      </View>
    </View>
  );
}

/** Type to find an exercise in the person's list, or create it there and then. */
function ExercisePicker({ target, workout, onDone }: { target: LogbookTarget; workout: WorkoutResponse; onDone: () => void }) {
  const { t } = useTranslation();
  const { palette } = useTheme();
  const [text, setText] = useState('');
  const { list, create } = useExercises(target, text);
  const actions = useWorkout(target, workout.finishedAt ? workout.id : undefined);
  const inWorkout = new Set(workout.exercises.map((e) => e.exerciseId));
  const suggestions = (list.data ?? []).filter((e) => !inWorkout.has(e.id));
  const exact = (list.data ?? []).some((e) => e.name.toLocaleLowerCase() === text.trim().replace(/\s+/g, ' ').toLocaleLowerCase());
  const pick = (exerciseId: string) => actions.addExercise.mutate({ workoutId: workout.id, exerciseId }, { onSuccess: onDone });

  return (
    <View className="gap-2">
      <TextInput
        accessibilityLabel={t('mobile.workouts.searchExercise')}
        placeholder={t('mobile.workouts.searchExercise')}
        placeholderTextColor={palette['--color-text-secondary']}
        value={text}
        onChangeText={setText}
        autoFocus
        className={inputClass}
      />
      {create.isError && <ErrorMessage error={create.error} />}
      <View className="overflow-hidden rounded-lg border border-border bg-surface">
        {suggestions.map((e) => (
          <Pressable key={e.id} accessibilityRole="button" onPress={() => pick(e.id)} className="border-b border-border px-4 py-3">
            <Text className="font-inter text-base text-foreground">{e.name}</Text>
          </Pressable>
        ))}
        {text.trim() !== '' && !exact && (
          <Pressable
            accessibilityRole="button"
            onPress={() => create.mutate(text, { onSuccess: (created) => pick(created.id) })}
            className="px-4 py-3"
          >
            <Text className="font-inter-semibold text-base text-foreground">{t('mobile.workouts.create', { name: text.trim() })}</Text>
            <Text className="font-inter text-sm text-muted-foreground">{t('mobile.workouts.createHint')}</Text>
          </Pressable>
        )}
      </View>
      {list.isSuccess && suggestions.length === 0 && text.trim() === '' && (
        <Text className="font-inter text-sm text-muted-foreground">{t('mobile.workouts.noPresetLibrary')}</Text>
      )}
      <Button variant="outline" onPress={onDone}>
        {t('common.cancel')}
      </Button>
    </View>
  );
}
