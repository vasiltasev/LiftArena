import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it, vi } from 'vitest';
import { accountApi, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;

describe('timesheets', () => {
  it('shows hours with classes and appointments, flags a forgotten clock-out, corrects it with a reason, and downloads CSV', async () => {
    const user = userEvent.setup();
    let corrected: unknown = null;
    let csvAsked = false;
    URL.createObjectURL = vi.fn(() => 'blob:timesheet');
    URL.revokeObjectURL = vi.fn();
    const entry = {
      id: 'e-1', gymUserId: 'gu-marko', firstName: 'Marko', lastName: 'Ilievski', locationId: 'loc-1', clockInAt: '2026-12-14T07:00:00Z', clockOutAt: null, hours: null,
      needsReview: true, originalClockInAt: null, originalClockOutAt: null, editReason: null, editedAt: null,
    };
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
        HttpResponse.json({ gymId, gymUserId: 'gu-owner', roles: ['Owner'], locationIds: [], permissions: ['Staff.Read', 'TimeClock.Manage'], gymReadOnly: false }),
      ),
      http.get(api(`/api/v1/gyms/${gymId}/locations`), () => HttpResponse.json([{ id: 'loc-1', name: 'Centar', address: null, city: null, timeZone: 'Europe/Skopje', maxCapacity: null, isActive: true, hours: [] }])),
      http.get(api(`/api/v1/gyms/${gymId}/timesheets`), ({ request }) => {
        if (new URL(request.url).searchParams.get('format') === 'csv') {
          csvAsked = true;
          return new HttpResponse('Staff,Hours\n', { headers: { 'Content-Type': 'text/csv' } });
        }

        return HttpResponse.json([{ gymUserId: 'gu-marko', firstName: 'Marko', lastName: 'Ilievski', hours: 31.5, entries: 5, openEntries: corrected ? 0 : 1, classes: 6, appointments: 4 }]);
      }),
      http.get(api(`/api/v1/gyms/${gymId}/time-clock/entries`), () =>
        HttpResponse.json([corrected ? { ...entry, needsReview: false, clockOutAt: '2026-12-14T15:00:00Z', hours: 8, editReason: 'Forgot' } : entry]),
      ),
      http.patch(api(`/api/v1/gyms/${gymId}/time-clock/entries/e-1`), async ({ request }) => {
        corrected = await request.json();
        return HttpResponse.json({ ...entry, needsReview: false });
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/staff/timesheets');

    expect(await screen.findByRole('cell', { name: /Marko Ilievski/ })).toBeInTheDocument();
    expect(screen.getByRole('cell', { name: '31.5' })).toBeInTheDocument();
    expect(screen.getByText('1 entry left open needs a correction.')).toBeInTheDocument();
    expect(screen.getByText('Forgot to clock out?')).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Correct: Marko Ilievski' }));
    await user.type(screen.getByLabelText('Clock out'), '2026-12-14T16:00');
    expect(screen.getByRole('button', { name: 'Save' })).toBeDisabled(); // a reason is required
    await user.type(screen.getByLabelText('Reason'), 'Forgot');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(corrected).toMatchObject({ reason: 'Forgot', clockOutAt: new Date('2026-12-14T16:00').toISOString() }));
    await waitFor(() => expect(screen.queryByText('Forgot to clock out?')).not.toBeInTheDocument());

    await user.click(screen.getByRole('button', { name: 'Download CSV' }));
    await waitFor(() => expect(csvAsked).toBe(true));
    expect(URL.createObjectURL).toHaveBeenCalled();
  });
});
