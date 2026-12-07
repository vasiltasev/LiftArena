import { Redirect } from 'expo-router';
import { useSelectedGym } from '@/gym/SelectedGymProvider';

/** Start: members who haven't picked a gym go to the gym picker, everyone else to the tabs. */
export default function Index() {
  const { gym } = useSelectedGym();
  return <Redirect href={gym ? '/home' : '/choose-gym'} />;
}
