import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const note = (over: Record<string, unknown> = {}) => ({
  id: 'n-1', gymId: ironPeak.gymId, type: 'class_booked', category: 'Bookings', title: 'Booked: Spin', body: 'Mon 18:00 at Centar',
  link: 'class/cs-1', createdAt: '2026-12-17T10:00:00Z', read: false, ...over,
});

describe('notifications', () => {
  it('shows the unread count on the bell, lists the latest, marks all read and opens the inbox page', async () => {
    const user = userEvent.setup();
    let unread = 2;
    let readAll = '';
    signedIn();
    server.use(
      http.get(api('/api/v1/me/notifications/unread-count'), () => HttpResponse.json({ count: unread })),
      http.get(api('/api/v1/me/notifications'), () =>
        HttpResponse.json({ items: [note(), note({ id: 'n-2', title: 'Reminder: Pilates', read: unread === 0 })], nextCursor: null }),
      ),
      http.post(api('/api/v1/me/notifications/read-all'), ({ request }) => {
        readAll = new URL(request.url).searchParams.get('gymId') ?? '';
        unread = 0;
        return new HttpResponse(null, { status: 204 });
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/account');

    const bell = await screen.findByRole('button', { name: /Notifications.*2 unread/ });
    await user.click(bell);
    const panel = await screen.findByRole('dialog', { name: 'Notifications' });
    expect(await within(panel).findByText('Booked: Spin')).toBeInTheDocument();
    expect(within(panel).getByText('Reminder: Pilates')).toBeInTheDocument();

    await user.click(within(panel).getByRole('button', { name: 'Mark all as read' }));
    await waitFor(() => expect(readAll).toBe(ironPeak.gymId));
    await waitFor(() => expect(screen.queryByText(/2 unread/)).not.toBeInTheDocument());

    await user.click(within(panel).getByRole('link', { name: 'See all notifications' }));
    expect(await screen.findByRole('heading', { name: 'Notifications', level: 1 })).toBeInTheDocument();
  });

  it('pages older notifications and shows the empty state', async () => {
    const user = userEvent.setup();
    signedIn();
    server.use(
      http.get(api('/api/v1/me/notifications'), ({ request }) =>
        new URL(request.url).searchParams.get('cursor') === 'c-2'
          ? HttpResponse.json({ items: [note({ id: 'n-old', title: 'Older one', read: true })], nextCursor: null })
          : HttpResponse.json({ items: [note()], nextCursor: 'c-2' }),
      ),
      ...accountApi(),
    );
    await renderRoute('/dashboard/notifications');
    expect(await screen.findByText('Booked: Spin')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Show older' }));
    expect(await screen.findByText('Older one')).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Show older' })).not.toBeInTheDocument();
  });

  it('says so when there is nothing yet', async () => {
    signedIn();
    server.use(...accountApi());
    await renderRoute('/dashboard/notifications');
    expect(await screen.findByText(/No notifications yet/)).toBeInTheDocument();
  });

  it('turns a channel off from the account page', async () => {
    const user = userEvent.setup();
    let sent: unknown;
    const prefs = (email: boolean) => [
      { category: 'Reminders', channels: [{ channel: 'Push', enabled: true }, { channel: 'Email', enabled: email }] },
    ];
    signedIn();
    server.use(
      http.get(api('/api/v1/me/notification-preferences'), () => HttpResponse.json(prefs(true))),
      http.put(api('/api/v1/me/notification-preferences'), async ({ request }) => {
        sent = await request.json();
        return HttpResponse.json(prefs(false));
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/account');
    const email = await screen.findByRole('checkbox', { name: 'Reminders before classes and appointments: Email' });
    expect(email).toBeChecked();
    await user.click(email);
    await waitFor(() => expect(email).not.toBeChecked());
    expect(sent).toEqual({ changes: [{ category: 'Reminders', channel: 'Email', enabled: false }] });
    expect(screen.getByText(/Quiet hours: between 22:00 and 08:00/)).toBeInTheDocument();
  });
});
