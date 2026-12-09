import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, brandingOf, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

const gymId = ironPeak.gymId;
const ownerAccess = http.get(api(`/api/v1/gyms/${gymId}/me`), () =>
  HttpResponse.json({ gymId, gymUserId: 'gu-1', roles: ['Owner'], locationIds: [], permissions: ['Gym.Read', 'Branding.Edit'] }),
);

async function open(...handlers: Parameters<typeof server.use>) {
  signedIn();
  server.use(...handlers, ownerAccess, ...accountApi());
  const result = await renderRoute('/dashboard/settings/branding');
  await screen.findByRole('heading', { name: 'Branding' });
  return result;
}

describe('branding', () => {
  it('dresses the whole dashboard in the gym’s brand', async () => {
    await open();

    await waitFor(() => expect(document.documentElement.style.getPropertyValue('--brand-primary').toUpperCase()).toBe('#B91C1C'));
    expect(document.documentElement.style.getPropertyValue('--brand-font-heading')).toBe('Montserrat');
  });

  it('saves with the loaded version as If-Match', async () => {
    let ifMatch: string | null = null;
    let body: unknown;
    const user = userEvent.setup();
    await open(
      http.put(api(`/api/v1/gyms/${gymId}/branding`), async ({ request }) => {
        ifMatch = request.headers.get('If-Match');
        body = await request.json();
        return HttpResponse.json(brandingOf({ primaryColor: '#0F766E', version: 8 }));
      }),
    );

    const primary = await screen.findByRole('textbox', { name: 'Primary color' });
    await user.clear(primary);
    await user.type(primary, '#0F766E');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(ifMatch).toBe('"7"'));
    expect(body).toEqual({ primaryColor: '#0F766E', secondaryColor: '#1F2937', accentColor: '#F59E0B', fontFamily: 'Montserrat' });
  });

  it('warns about a hard-to-read primary color but still allows saving', async () => {
    const user = userEvent.setup();
    await open();

    const primary = await screen.findByRole('textbox', { name: 'Primary color' });
    await user.clear(primary);
    await user.type(primary, '#777777');

    expect(screen.getByText(/reaches only .*:1 contrast/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save' })).toBeEnabled();
  });

  it('reloads the other person’s change when someone saved in between (412)', async () => {
    let gets = 0;
    const user = userEvent.setup();
    await open(
      http.get(api(`/api/v1/gyms/${gymId}/branding`), () => {
        gets += 1;
        return HttpResponse.json(gets === 1 ? brandingOf() : brandingOf({ primaryColor: '#123456', version: 9 }));
      }),
      http.put(api(`/api/v1/gyms/${gymId}/branding`), () => HttpResponse.json({ code: 'common.precondition_failed' }, { status: 412 })),
    );

    const primary = await screen.findByRole('textbox', { name: 'Primary color' });
    await user.clear(primary);
    await user.type(primary, '#0F766E');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Primary color' })).toHaveValue('#123456'));
  });

  it('shows the logo and removes it at once; unsaved color changes survive the new version', async () => {
    const user = userEvent.setup();
    let removed = false;
    await open(
      http.get(api(`/api/v1/gyms/${gymId}/branding`), () =>
        HttpResponse.json(removed ? brandingOf({ version: 8 }) : { ...brandingOf(), logoUrl: 'http://localhost:10000/devstoreaccount1/branding/g/logo-1.png' }),
      ),
      http.delete(api(`/api/v1/gyms/${gymId}/branding/logo`), () => {
        removed = true;
        return HttpResponse.json({ ...brandingOf({ version: 8 }), logoUrl: null, heroImageUrl: null });
      }),
    );

    const primary = await screen.findByRole('textbox', { name: 'Primary color' });
    await user.clear(primary);
    await user.type(primary, '#0F766E');
    expect(screen.getAllByRole('img', { name: 'Logo' })[0]).toHaveAttribute('src', expect.stringContaining('logo-1.png'));

    await user.click(screen.getByRole('button', { name: 'Remove: Logo' }));

    await waitFor(() => expect(screen.queryByRole('img', { name: 'Logo' })).not.toBeInTheDocument());
    expect(screen.getByRole('textbox', { name: 'Primary color' })).toHaveValue('#0F766E');
  });
});
