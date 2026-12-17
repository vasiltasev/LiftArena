import { fireEvent, screen, waitFor } from '@testing-library/react-native';
import AsyncStorage from '@react-native-async-storage/async-storage';
import { router, useLocalSearchParams } from 'expo-router';
import { setupApi } from '@/lib/api';
import { i18n } from '@/lib/i18n';
import { fakeApi, on, renderScreen } from '@/test/render';
import Conversation from '@/app/messages/[id]';
import NewConversation from '@/app/messages/new';
import { routeFor } from '@/notifications/push';

const access = { status: 200, body: { gymId: 'g-1', gymUserId: 'gu-ana', roles: ['Member'], locationIds: [], permissions: ['Messages.Use'], gymReadOnly: false } };
const withMarko = (unread: number, blocked = false) => ({
  id: 'c-1', type: 'MemberStaff', member: { gymUserId: 'gu-ana', name: 'Ana Petrovska' }, staff: { gymUserId: 'gu-marko', name: 'Marko Ilievski' },
  lastMessageAt: '2026-12-17T16:12:00Z', lastMessagePreview: 'See you at 18:00', unread, blocked, reported: false, reportReason: null,
});
const message = (id: string, body: string, mine: boolean, sentAt: string) => ({
  id, senderGymUserId: mine ? 'gu-ana' : 'gu-marko', senderName: mine ? 'Ana Petrovska' : 'Marko Ilievski', fromMember: mine, body, sentAt, editedAt: null, deleted: false, mine,
});

beforeAll(setupApi);
beforeEach(async () => {
  await i18n.changeLanguage('en');
  await AsyncStorage.setItem('liftarena.selectedGym', JSON.stringify({ id: 'g-1', slug: 'iron-peak', name: 'Iron Peak' }));
});
afterEach(() => jest.clearAllMocks());

describe('messages', () => {
  it('starts a conversation with the reception or a trainer', async () => {
    let started: unknown = null;
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/me', access),
      on('GET', '/api/v1/gyms/g-1/conversations/contacts', { status: 200, body: [{ gymUserId: 'gu-marko', name: 'Marko Ilievski', role: 'Trainer' }] }),
      on('POST', '/api/v1/gyms/g-1/conversations', (r) => {
        started = r.body;
        return { status: 200, body: withMarko(0) };
      }),
    );
    await renderScreen(<NewConversation />);

    expect(await screen.findByText('Iron Peak · reception')).toBeOnTheScreen();
    await fireEvent.press(await screen.findByText('Marko Ilievski'));
    await waitFor(() => expect(started).toEqual({ staffGymUserId: 'gu-marko', memberGymUserId: null }));
    expect(router.replace).toHaveBeenCalledWith({ pathname: '/messages/[id]', params: { id: 'c-1' } });
  });

  it('shows the conversation, marks it read, says Seen and sends', async () => {
    jest.mocked(useLocalSearchParams).mockReturnValue({ id: 'c-1' });
    let read = false;
    let sent: { body: unknown } | null = null;
    fakeApi(
      on('GET', '/api/v1/gyms/g-1/me', access),
      on('GET', '/api/v1/gyms/g-1/conversations', () => ({ status: 200, body: [withMarko(read ? 0 : 1)] })),
      on('GET', '/api/v1/gyms/g-1/conversations/c-1/messages', {
        status: 200,
        body: {
          items: [message('m-2', 'See you at 18:00', false, '2026-12-17T16:12:00Z'), message('m-1', 'Can we train tomorrow?', true, '2026-12-17T16:00:00Z')],
          nextCursor: null,
          otherSideReadAt: '2026-12-17T16:11:00Z',
        },
      }),
      on('POST', '/api/v1/gyms/g-1/conversations/c-1/read', () => {
        read = true;
        return { status: 204 };
      }),
      on('POST', '/api/v1/gyms/g-1/conversations/c-1/messages', (r) => {
        sent = { body: r.body }; // the fake API has no headers; the key is checked by the web test
        return { status: 201, body: message('m-3', 'Great!', true, '2026-12-17T16:20:00Z') };
      }),
    );
    await renderScreen(<Conversation />);

    expect(await screen.findByText('See you at 18:00')).toBeOnTheScreen();
    expect(screen.getByText(/· Seen/)).toBeOnTheScreen();
    await waitFor(() => expect(read).toBe(true));
    await fireEvent.changeText(screen.getByLabelText('Write a message'), 'Great!');
    await fireEvent.press(screen.getByRole('button', { name: 'Send' }));
    await waitFor(() => expect(sent?.body).toEqual({ body: 'Great!' }));
  });

  it('opens the conversation from a push tap', () => {
    expect(routeFor('messages/c-1')).toEqual({ pathname: '/messages/[id]', params: { id: 'c-1' } });
  });
});
