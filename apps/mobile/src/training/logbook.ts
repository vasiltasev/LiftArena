import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import {
  addMemberSet,
  addMemberWorkoutExercise,
  addMySet,
  addMyWorkoutExercise,
  createMemberExercise,
  createMyExercise,
  deleteMemberSet,
  deleteMySet,
  finishMemberWorkout,
  finishMyWorkout,
  getMemberExercises,
  getMemberOpenWorkout,
  getMemberWorkout,
  getMyExercises,
  getMyOpenWorkout,
  getMyWorkout,
  startMemberWorkout,
  startMyWorkout,
  updateMemberSet,
  updateMySet,
  type SetRequest,
  type WorkoutResponse,
} from '@liftarena/shared/api';

/**
 * Whose logbook a screen writes in (#184): my own (`/me`), or a member's as their assigned trainer
 * (`/gyms/{gymId}/members/{gymUserId}`). The API checks access; the screens are the same.
 */
export type LogbookTarget = { kind: 'me'; gymId: string } | { kind: 'member'; gymId: string; gymUserId: string };

const api = (target: LogbookTarget) =>
  target.kind === 'me'
    ? {
        open: () => getMyOpenWorkout(),
        get: (id: string) => getMyWorkout(id),
        start: () => startMyWorkout({ gymId: target.gymId }),
        addExercise: (workoutId: string, exerciseId: string) => addMyWorkoutExercise(workoutId, { exerciseId }),
        addSet: (itemId: string, set: SetRequest) => addMySet(itemId, set),
        changeSet: (setId: string, set: SetRequest) => updateMySet(setId, set),
        deleteSet: (setId: string) => deleteMySet(setId),
        finish: (workoutId: string) => finishMyWorkout(workoutId),
        exercises: (search?: string) => getMyExercises(search ? { search } : undefined),
        createExercise: (name: string) => createMyExercise({ name }),
      }
    : {
        open: () => getMemberOpenWorkout(target.gymId, target.gymUserId),
        get: (id: string) => getMemberWorkout(target.gymId, target.gymUserId, id),
        start: () => startMemberWorkout(target.gymId, target.gymUserId),
        addExercise: (workoutId: string, exerciseId: string) => addMemberWorkoutExercise(target.gymId, target.gymUserId, workoutId, { exerciseId }),
        addSet: (itemId: string, set: SetRequest) => addMemberSet(target.gymId, target.gymUserId, itemId, set),
        changeSet: (setId: string, set: SetRequest) => updateMemberSet(target.gymId, target.gymUserId, setId, set),
        deleteSet: (setId: string) => deleteMemberSet(target.gymId, target.gymUserId, setId),
        finish: (workoutId: string) => finishMemberWorkout(target.gymId, target.gymUserId, workoutId),
        exercises: (search?: string) => getMemberExercises(target.gymId, target.gymUserId, search ? { search } : undefined),
        createExercise: (name: string) => createMemberExercise(target.gymId, target.gymUserId, { name }),
      };

const keyOf = (target: LogbookTarget) => (target.kind === 'me' ? ['training', 'me'] : ['training', 'member', target.gymId, target.gymUserId]);

/** A trainer's calls need the gym (it may still be loading); my own logbook doesn't. */
const ready = (target: LogbookTarget) => target.kind === 'me' || (Boolean(target.gymId) && Boolean(target.gymUserId));

/**
 * One workout screen's data and actions: the open workout (or one by id), and everything that changes it. Every action
 * returns the whole workout, which replaces the cached one, so the screen never shows half a change.
 */
export function useWorkout(target: LogbookTarget, workoutId?: string) {
  const client = useQueryClient();
  const calls = api(target);
  const key = [...keyOf(target), 'workout', workoutId ?? 'open'];
  const workout = useQuery({
    queryKey: key,
    queryFn: async () => ((workoutId ? await calls.get(workoutId) : await calls.open()) as WorkoutResponse | undefined) ?? null,
    enabled: ready(target),
  });
  const apply = (next: WorkoutResponse) => {
    client.setQueryData(key, next);
    // Everything else about workouts and exercises (history, records, the other screen's copy) refetches.
    const mine = key.join('/');
    void client.invalidateQueries({
      predicate: (q) => q.queryKey.join('/') !== mine && /workout|exercise|training/i.test(String(q.queryKey[0]) + String(q.queryKey[1] ?? '')),
    });
  };
  const options = { onSuccess: apply };

  return {
    workout,
    start: useMutation({ mutationFn: () => calls.start(), ...options }),
    addExercise: useMutation({ mutationFn: (v: { workoutId: string; exerciseId: string }) => calls.addExercise(v.workoutId, v.exerciseId), ...options }),
    addSet: useMutation({ mutationFn: (v: { itemId: string; set: SetRequest }) => calls.addSet(v.itemId, v.set), ...options }),
    changeSet: useMutation({ mutationFn: (v: { setId: string; set: SetRequest }) => calls.changeSet(v.setId, v.set), ...options }),
    deleteSet: useMutation({ mutationFn: (setId: string) => calls.deleteSet(setId), ...options }),
    finish: useMutation({ mutationFn: (id: string) => calls.finish(id), ...options }),
  };
}

/** The person's exercise list (suggestions while typing) and creating a new one on the spot. */
export function useExercises(target: LogbookTarget, search: string) {
  const client = useQueryClient();
  const calls = api(target);
  const list = useQuery({ queryKey: [...keyOf(target), 'exercises', search], queryFn: () => calls.exercises(search.trim() || undefined), enabled: ready(target) });
  const create = useMutation({
    mutationFn: (name: string) => calls.createExercise(name),
    onSuccess: () => void client.invalidateQueries({ queryKey: [...keyOf(target), 'exercises'] }),
  });
  return { list, create };
}

/** "3 × 8 at 60 kg" when every set was the same, else "8 × 60 kg, 6 × 62.5 kg". */
export function describeSets(sets: { reps: number; weightKg: number }[], at: (reps: number, kg: string) => string): string {
  if (sets.length === 0) return '';
  const kg = (n: number) => String(Number(n.toFixed(3)));
  const same = sets.every((s) => s.reps === sets[0]!.reps && s.weightKg === sets[0]!.weightKg);
  return same ? `${sets.length} × ${at(sets[0]!.reps, kg(sets[0]!.weightKg))}` : sets.map((s) => at(s.reps, kg(s.weightKg))).join(', ');
}
