import { Redirect } from 'expo-router';
import { useSessionStatus } from '@/auth/session';
import { useSelectedGym } from '@/gym/SelectedGymProvider';

/** Start: signed out → welcome; signed in without a gym → gym picker; otherwise the tabs. */
export default function Index() {
  const session = useSessionStatus();
  const { gym } = useSelectedGym();
  if (session === 'signedOut') return <Redirect href="/welcome" />;
  return <Redirect href={gym ? '/home' : '/choose-gym'} />;
}
