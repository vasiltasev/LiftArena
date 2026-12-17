import { useMutation } from '@tanstack/react-query';
import { router } from 'expo-router';
import { useTranslation } from 'react-i18next';
import { ActivityIndicator, Pressable, Text, View } from 'react-native';
import { startConversation, useGetMessageContacts, useGetMyMembers, type StartConversationRequest } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Screen } from '@/components/Screen';
import { useSelectedGym } from '@/gym/SelectedGymProvider';
import { useTheme } from '@/theme/ThemeProvider';
import { useAppView } from '@/staff/view';

/**
 * New conversation (#186). Members write to the gym (reception) or a trainer / specialist; trainers write to their
 * assigned members. Opening one that exists just opens it.
 */
export default function NewConversation() {
  const { t } = useTranslation();
  const { gym } = useSelectedGym();
  const { palette } = useTheme();
  const gymId = gym?.id ?? '';
  const { view } = useAppView();
  const staffView = view === 'staff';
  const contacts = useGetMessageContacts(gymId, { query: { enabled: Boolean(gym) && !staffView } });
  const members = useGetMyMembers(gymId, { query: { enabled: Boolean(gym) && staffView } });
  const start = useMutation({
    mutationFn: (request: StartConversationRequest) => startConversation(gymId, request),
    onSuccess: (c) => router.replace({ pathname: '/messages/[id]', params: { id: c.id } }),
  });
  const rows = staffView
    ? (members.data ?? []).map((m) => ({ key: m.gymUserId, name: `${m.firstName} ${m.lastName}`.trim(), hint: t(`mobile.members.types.${m.type}`), request: { memberGymUserId: m.gymUserId, staffGymUserId: null } }))
    : [
        { key: 'gym', name: t('mobile.messages.reception', { gym: gym?.name ?? '' }), hint: t('mobile.messages.receptionHint'), request: { staffGymUserId: null, memberGymUserId: null } },
        ...(contacts.data ?? []).map((c) => ({ key: c.gymUserId, name: c.name, hint: t(`mobile.messages.roles.${c.role}`), request: { staffGymUserId: c.gymUserId, memberGymUserId: null } })),
      ];
  const loading = staffView ? members.isPending : contacts.isPending;
  const failed = staffView ? members : contacts;

  return (
    <Screen back title={t('mobile.messages.new')}>
      {start.isError && <ErrorMessage error={start.error} />}
      {loading && <ActivityIndicator color={palette['--brand-primary']} />}
      {failed.isError && <ErrorMessage error={failed.error} onRetry={() => void failed.refetch()} />}
      {staffView && members.isSuccess && rows.length === 0 && <Text className="font-inter text-base text-muted-foreground">{t('mobile.messages.noMembers')}</Text>}
      <View className="overflow-hidden rounded-lg border border-border bg-surface">
        {rows.map((r) => (
          <Pressable key={r.key} accessibilityRole="button" disabled={start.isPending} onPress={() => start.mutate(r.request)} className="border-b border-border px-4 py-3">
            <Text className="font-inter-semibold text-base text-foreground">{r.name}</Text>
            <Text className="font-inter text-sm text-muted-foreground">{r.hint}</Text>
          </Pressable>
        ))}
      </View>
    </Screen>
  );
}
