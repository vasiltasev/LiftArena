import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, ironPeak, me, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const owner = http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
  HttpResponse.json({ gymId, gymUserId: 'gu-1', roles: ['Owner'], locationIds: [], permissions: ['Gym.Read', 'Settings.Manage', 'Waiver.Manage', 'Waiver.Sign'], gymReadOnly: false }),
);

describe('waiver editor', () => {
  it('saves the starter text as a draft and publishes it as version 1', async () => {
    const user = userEvent.setup();
    const calls: string[] = [];
    let saved: Record<string, unknown> = {};
    signedIn();
    server.use(
      owner,
      http.get(api(`/api/v1/gyms/${gymId}/waiver/draft`), () =>
        HttpResponse.json({ title: 'Assumption of risk and gym rules', body: 'By signing...', requiresResign: false, saved: false, activeVersion: null }),
      ),
      http.put(api(`/api/v1/gyms/${gymId}/waiver/draft`), async ({ request }) => {
        calls.push('save');
        saved = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ ...saved, saved: true, activeVersion: null });
      }),
      http.post(api(`/api/v1/gyms/${gymId}/waiver/draft/publish`), () => {
        calls.push('publish');
        return HttpResponse.json({ id: 'w-1', version: 1, title: 'x', body: 'y', requiresResign: false, publishedAt: '2026-12-09T10:00:00Z' });
      }),
      ...accountApi(),
    );
    await renderRoute('/dashboard/settings/waiver');

    expect(await screen.findByText(/not legal advice/)).toBeInTheDocument();
    expect(screen.queryByRole('checkbox', { name: /signs this version again/ })).not.toBeInTheDocument(); // nothing older to re-sign
    await user.type(screen.getByRole('textbox', { name: 'Text' }), ' Extra rule.');
    await user.click(screen.getByRole('button', { name: 'Publish as version 1' }));

    await waitFor(() => expect(calls).toEqual(['save', 'publish'])); // unsaved changes go in before publishing
    expect(saved).toMatchObject({ title: 'Assumption of risk and gym rules', body: 'By signing... Extra rule.' });
  });
});

describe('signing on the web', () => {
  const publicGym = {
    id: gymId, slug: 'iron-peak', name: 'Iron Peak', tagline: null, status: 'Active', locations: [],
    branding: { primaryColor: '#B91C1C', secondaryColor: '#1F2937', accentColor: '#F59E0B', fontFamily: 'Inter', logoUrl: null, heroImageUrl: null, version: 1 },
  };
  const active = { id: 'w-2', version: 2, title: 'Gym rules', body: 'Train safely.', requiresResign: true, publishedAt: '2026-12-01T10:00:00Z' };

  it('a minor types their name and a guardian’s, then sees it signed', async () => {
    const user = userEvent.setup();
    let body: Record<string, unknown> = {};
    let signed = false;
    signedIn();
    server.use(
      http.get(api('/api/v1/public/gyms/iron-peak'), () => HttpResponse.json(publicGym)),
      http.get(api(`/api/v1/gyms/${gymId}/me/waiver`), () =>
        HttpResponse.json(signed
          ? { needsSignature: false, isMinor: true, active, signed: { id: 's-1', version: 2, signedName: 'Ana Petrova', guardianName: 'Marko Petrov', signedAt: '2026-12-09T10:00:00Z', pdfUrl: null } }
          : { needsSignature: true, isMinor: true, active, signed: null }),
      ),
      http.post(api(`/api/v1/gyms/${gymId}/waiver/sign`), async ({ request }) => {
        body = (await request.json()) as Record<string, unknown>;
        signed = true;
        return HttpResponse.json({}, { status: 201 });
      }),
      ...accountApi({ profile: { ...me, firstName: 'Ana', lastName: 'Petrova' } }),
    );
    await renderRoute('/g/iron-peak/waiver');

    expect(await screen.findByText('Train safely.')).toBeInTheDocument();
    expect(screen.getByRole('textbox', { name: 'Your full name' })).toHaveValue('Ana Petrova');
    expect(screen.getByRole('button', { name: 'Sign' })).toBeDisabled();
    await user.type(screen.getByRole('textbox', { name: "Parent or guardian's full name" }), 'Marko Petrov');
    await user.click(screen.getByRole('checkbox', { name: /I have read the waiver/ }));
    await user.click(screen.getByRole('button', { name: 'Sign' }));

    expect(await screen.findByText(/Version 2 signed on/)).toBeInTheDocument();
    expect(body).toEqual({ templateId: 'w-2', signedName: 'Ana Petrova', guardianName: 'Marko Petrov' });
  });
});
