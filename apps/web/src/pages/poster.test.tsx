import { screen } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { accountApi, brandingOf, ironPeak, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { api, server } from '@/test/server';

describe('QR poster', () => {
  it('shows the gym, a QR code for its public page and both languages at once', async () => {
    signedIn();
    server.use(
      http.get(api(`/api/v1/gyms/${ironPeak.gymId}`), () =>
        HttpResponse.json({ id: ironPeak.gymId, slug: 'iron-peak', name: 'Iron Peak', tagline: null, defaultTimeZone: 'Europe/Skopje', currency: 'MKD', defaultLanguage: 'mk', status: 'Active', trialEndsAt: null }),
      ),
      http.get(api(`/api/v1/gyms/${ironPeak.gymId}/branding`), () => HttpResponse.json({ ...brandingOf(), logoUrl: null, heroImageUrl: null })),
      ...accountApi(),
    );

    await renderRoute('/print/poster');

    expect(await screen.findByRole('heading', { name: 'Iron Peak' })).toBeInTheDocument();
    expect(screen.getByText('Скенирај и зачлени се')).toBeInTheDocument();
    expect(screen.getByText('Scan to join')).toBeInTheDocument();
    expect(screen.getByText(`${window.location.host}/g/iron-peak`)).toBeInTheDocument();
    expect(await screen.findByRole('img', { name: 'QR code of the gym page' })).toHaveAttribute('src', expect.stringMatching(/^data:image\/svg\+xml/));
    expect(screen.getByRole('button', { name: 'Print' })).toBeInTheDocument();
  });
});
