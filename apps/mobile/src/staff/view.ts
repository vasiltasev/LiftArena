import AsyncStorage from '@react-native-async-storage/async-storage';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useGetMyGymAccess } from '@liftarena/shared/api';
import { useSelectedGym } from '@/gym/SelectedGymProvider';

export type AppView = 'staff' | 'member';

const key = (gymId: string) => `liftarena.view.${gymId}`;

/**
 * Which tabs this person sees at the selected gym (#128, design/screens.md): trainers and specialists get the staff
 * tabs, everyone else the member tabs. Someone who is both (a trainer who also trains here) can switch in Profile; the
 * choice is remembered per gym. Owners, managers and the desk work on the web, so their app stays the member app.
 */
export function useAppView() {
  const { gym } = useSelectedGym();
  const gymId = gym?.id ?? '';
  const queryClient = useQueryClient();
  const access = useGetMyGymAccess(gymId, { query: { enabled: Boolean(gym) } });
  const roles = access.data?.roles ?? [];
  const isTrainer = roles.includes('Trainer');
  const isProvider = isTrainer || roles.includes('Specialist');
  const isMember = roles.includes('Member');
  const stored = useQuery({ queryKey: ['app-view', gymId], queryFn: async () => (await AsyncStorage.getItem(key(gymId))) as AppView | null, enabled: Boolean(gym) });
  const save = useMutation({
    mutationFn: async (view: AppView) => {
      await AsyncStorage.setItem(key(gymId), view);
      return view;
    },
    onSuccess: (view) => queryClient.setQueryData(['app-view', gymId], view),
  });

  const view: AppView = !isProvider ? 'member' : !isMember ? 'staff' : (stored.data ?? 'staff');
  return {
    view,
    isTrainer,
    isProvider,
    canSwitch: isProvider && isMember,
    gymUserId: access.data?.gymUserId ?? '',
    isPending: access.isPending || stored.isPending,
    setView: (next: AppView) => save.mutate(next),
  };
}

/**
 * The window the Requests tab and its badge ask about (yesterday to two weeks ahead), fixed when the screen opens so
 * both share one cached request.
 */
export function useRequestWindow() {
  const [range] = useState(() => {
    const day = new Date();
    day.setMinutes(0, 0, 0);
    return { from: new Date(day.getTime() - 86_400_000).toISOString(), to: new Date(day.getTime() + 14 * 86_400_000).toISOString() };
  });
  return range;
}
