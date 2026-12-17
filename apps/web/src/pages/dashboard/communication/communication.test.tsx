import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const conversation = (unread: number, blocked = false) => ({
  id: 'c-1', type: 'MemberGym', member: { gymUserId: 'gu-ana', name: 'Ana Petrovska' }, staff: null, lastMessageAt: '2026-12-17T16:12:00Z',
  lastMessagePreview: 'Is the sauna open tonight?', unread, blocked, reported: false, reportReason: null,
});
const message = (id: string, body: string, fromMember: boolean) => ({
  id, senderGymUserId: fromMember ? 'gu-ana' : 'gu-desk', senderName: fromMember ? 'Ana Petrovska' : 'Elena K.', fromMember, body,
  sentAt: '2026-12-17T16:12:00Z', editedAt: null, deleted: false, mine: !fromMember,
});

describe('communication', () => {
  it('lists the inbox with unread counts, opens a conversation, marks it read, replies with a key and blocks', async () => {
    const user = userEvent.setup();
    let read = false;
    let sent: { body: unknown; key: string | null } | null = null;
    let blocked = false;
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
        HttpResponse.json({ gymId, gymUserId: 'gu-desk', roles: ['FrontDesk'], locationIds: [], permissions: ['Inbox.Answer', 'Messages.Use'], gymReadOnly: false }),
      ),
      http.get(api(`/api/v1/gyms/${gymId}/inbox`), () => HttpResponse.json([conversation(read ? 0 : 1, blocked)])),
      http.get(api(`/api/v1/gyms/${gymId}/conversations/c-1/messages`), () =>
        HttpResponse.json({
          items: sent ? [message('m-2', 'Yes, until 22:00.', false), message('m-1', 'Is the sauna open tonight?', true)] : [message('m-1', 'Is the sauna open tonight?', true)],
          nextCursor: null,
          otherSideReadAt: null,
        }),
      ),
      http.post(api(`/api/v1/gyms/${gymId}/conversations/c-1/read`), () => {
        read = true;
        return new HttpResponse(null, { status: 204 });
      }),
      http.post(api(`/api/v1/gyms/${gymId}/conversations/c-1/messages`), async ({ request }) => {
        sent = { body: await request.json(), key: request.headers.get('Idempotency-Key') };
        return HttpResponse.json(message('m-2', 'Yes, until 22:00.', false), { status: 201 });
      }),
      http.post(api(`/api/v1/gyms/${gymId}/conversations/c-1/block`), () => {
        blocked = true;
        return HttpResponse.json(conversation(0, true));
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/communication');

    expect(await screen.findByRole('tab', { name: 'Inbox (1)' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: /Ana Petrovska/ }));
    const thread = await screen.findByRole('list', { name: 'Conversation' });
    expect(within(thread).getByText('Is the sauna open tonight?')).toBeInTheDocument();
    await waitFor(() => expect(read).toBe(true));

    await user.type(screen.getByLabelText('Reply'), 'Yes, until 22:00.');
    await user.click(screen.getByRole('button', { name: 'Send' }));
    await waitFor(() => expect(sent?.body).toEqual({ body: 'Yes, until 22:00.' }));
    expect(sent?.key).toBeTruthy();
    expect(await within(screen.getByRole('list', { name: 'Conversation' })).findByText('Yes, until 22:00.')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Block' }));
    expect(await screen.findByText(/the member can't write here/)).toBeInTheDocument();
  });

  it('is in the menu only for people who answer the inbox', async () => {
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
        HttpResponse.json({ gymId, gymUserId: 'gu-t', roles: ['Trainer'], locationIds: [], permissions: ['Messages.Use'], gymReadOnly: false }),
      ),
      ...accountApi(),
    );
    await renderRoute('/dashboard/communication');

    expect(await screen.findByText("Only the desk, managers and owners answer the gym's messages.")).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Communication' })).not.toBeInTheDocument();
  });
});
