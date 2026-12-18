import { fireEvent, screen, waitFor } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { router, useLocalSearchParams } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import Workouts from '@/app/(tabs)/workouts';
import LogWorkout from '@/app/workouts/log';
import TrainerLog from '@/app/staff/member/log';
import { WorkoutCalendar } from '@/training/WorkoutCalendar';

const set = (id: string, setNumber: number, reps: number, weightKg: number, loggedByUserId = 'u-ana', loggedByName = 'Ana Petrovska', canEdit = true) => ({
  id, setNumber, reps, weightKg, loggedByUserId, loggedByName, canEdit,
});
const workout = (exercises: unknown[] = []) => ({
  id: 'w-1', userId: 'u-ana', gymId: 'g-1', date: '2026-12-17', trainingMode: 'Solo', trainerGymUserId: null,
  startedAt: '2026-12-17T16:40:00Z', finishedAt: null, notes: null, exercises,
});
const bench = (sets: unknown[]) => ({
  id: 'we-1', exerciseId: 'ex-bench', name: 'Bench press', order: 1, sets, lastTimeDate: '2026-12-15', lastTime: [{ reps: 8, weightKg: 60 }, { reps: 8, weightKg: 60 }],
});

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
});
afterEach(() => jest.clearAllMocks());

describe('workouts', () => {
  it('shows an empty history and starts a workout at my gym', async () => {
    let started: unknown = null;
    fakeApi(
      on('GET', '/api/v1/me/workouts/open', { status: 204 }),
      on('GET', '/api/v1/me/workouts', { status: 200, body: { items: [], nextCursor: null } }),
      on('POST', '/api/v1/me/workouts', (r) => {
        started = r.body;
        return { status: 201, body: workout() };
      }),
    );
    await renderScreen(<Workouts />);

    expect(await screen.findByText('No workouts yet')).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: 'Start a workout' }));
    await waitFor(() => expect(started).toEqual({ gymId: 'g-1' }));
    expect(router.push).toHaveBeenCalledWith('/workouts/log');
  });

  it('logs sets with the last-time hint, repeats the previous set, and adds an exercise created on the spot', async () => {
    const bodies: unknown[] = [];
    let current = workout([bench([set('s-1', 1, 8, 62.5)])]);
    fakeApi(
      on('GET', '/api/v1/me/workouts/open', () => ({ status: 200, body: current })),
      on('POST', '/api/v1/me/workout-exercises/we-1/sets', (r) => {
        bodies.push(r.body);
        current = workout([bench([set('s-1', 1, 8, 62.5), set('s-2', 2, 8, 62.5)])]);
        return { status: 200, body: current };
      }),
      on('GET', '/api/v1/me/exercises', { status: 200, body: [{ id: 'ex-bench', name: 'Bench press', archived: false }] }),
      on('POST', '/api/v1/me/exercises', (r) => ({ status: 201, body: { id: 'ex-dips', name: (r.body as { name: string }).name, archived: false } })),
      on('POST', '/api/v1/me/workouts/w-1/exercises', (r) => {
        bodies.push(r.body);
        current = workout([bench([set('s-1', 1, 8, 62.5)]), { ...bench([]), id: 'we-2', exerciseId: 'ex-dips', name: 'Dips machine', lastTime: [], lastTimeDate: null }]);
        return { status: 200, body: current };
      }),
    );
    await renderScreen(<LogWorkout />);

    expect(await screen.findByText('Bench press')).toBeOnTheScreen();
    expect(screen.getByText(/Last time .*2 × 8 × 60 kg/)).toBeOnTheScreen();
    expect(screen.getByText('8 × 62.5 kg')).toBeOnTheScreen();

    await fireEvent.press(screen.getByRole('button', { name: 'Add a set to Bench press' }));
    await waitFor(() => expect(bodies[0]).toEqual({ reps: null, weightKg: null })); // empty = repeat the previous set
    expect(await screen.findAllByText('8 × 62.5 kg')).toHaveLength(2);

    await fireEvent.press(screen.getByRole('button', { name: '+ Add exercise' }));
    await fireEvent.changeText(screen.getByLabelText('Type an exercise'), 'Dips machine');
    await fireEvent.press(await screen.findByText('Create “Dips machine”'));
    await waitFor(() => expect(bodies[1]).toEqual({ exerciseId: 'ex-dips' }));
    expect(await screen.findByText('Dips machine')).toBeOnTheScreen();
  });

  it('lets a trainer change only the sets they entered', async () => {
    jest.mocked(useLocalSearchParams).mockReturnValue({ id: 'gu-ana', name: 'Ana Petrovska' });
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/members/gu-ana/workouts/open', {
        status: 200,
        body: workout([bench([set('s-1', 1, 8, 60, 'u-ana', 'Ana Petrovska', false), set('s-2', 2, 6, 70, 'u-marko', 'Marko Ilievski', true)])]),
      }),
    );
    await renderScreen(<TrainerLog />);

    expect(await screen.findByText('You can change only the sets you logged. Your member sees everything you add.')).toBeOnTheScreen();
    expect(screen.getAllByText('Ana Petrovska')).toHaveLength(2); // the title and who entered set 1
    expect(screen.getByText('you')).toBeOnTheScreen();
    expect(screen.getByLabelText('Set 1: 8 × 60 kg')).toBeDisabled();
    await fireEvent.press(screen.getByLabelText('Set 2: 6 × 70 kg'));
    expect(screen.getByRole('button', { name: 'Delete set' })).toBeOnTheScreen();
  });

  it('marks the days with a workout in a month calendar and opens the workout of a day', async () => {
    const asked: string[] = [];
    fakeApi(
      on('GET', '/api/v1/me/workouts/days', (r) => {
        asked.push(new URL(r.url).search);
        return r.url.includes('from=2026-12-01')
          ? { status: 200, body: [{ date: '2026-12-03', workoutId: 'w-3' }, { date: '2026-12-17', workoutId: 'w-17a' }, { date: '2026-12-17', workoutId: 'w-17b' }] }
          : { status: 200, body: [] };
      }),
    );
    await renderScreen(<WorkoutCalendar today={new Date(2026, 11, 18)} />);

    expect(await screen.findByText('2 days with a workout this month')).toBeOnTheScreen();
    expect(screen.getByText('December 2026')).toBeOnTheScreen();
    await fireEvent.press(screen.getByRole('button', { name: 'Workout on 17 December' }));
    expect(router.push).toHaveBeenCalledWith({ pathname: '/workouts/[id]', params: { id: 'w-17a' } });
    expect(screen.getByRole('button', { name: 'Next month' })).toBeDisabled(); // no future months

    await fireEvent.press(screen.getByRole('button', { name: 'Previous month' }));
    expect(await screen.findByText('0 days with a workout this month')).toBeOnTheScreen();
    expect(asked).toEqual(['?from=2026-12-01&to=2026-12-31', '?from=2026-11-01&to=2026-11-30']);
  });
});
