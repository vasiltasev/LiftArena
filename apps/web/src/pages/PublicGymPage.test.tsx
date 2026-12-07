import { screen } from '@testing-library/react';
import { http, HttpResponse } from 'msw';
import { describe, expect, it } from 'vitest';
import { api, server } from '@/test/server';
import { renderRoute } from '@/test/render';

const gymUrl = api('/api/v1/public/gyms/:slug');

describe('public gym page', () => {
  it('shows the gym from the API', async () => {
    server.use(
      http.get(gymUrl, ({ params }) =>
        HttpResponse.json({ id: '0190a000-0000-7000-8000-000000000001', slug: params.slug, name: 'Iron Peak', tagline: 'Lift heavy.', status: 'Active' }),
      ),
    );

    await renderRoute('/g/iron-peak');

    expect(await screen.findByRole('heading', { name: 'Iron Peak' })).toBeInTheDocument();
    expect(screen.getByText('Lift heavy.')).toBeInTheDocument();
  });

  it('translates the API error code instead of showing the server text', async () => {
    server.use(
      http.get(gymUrl, () =>
        HttpResponse.json(
          { status: 404, code: 'tenancy.gym_not_found', detail: 'Gym not found (server English)', traceId: '00-abc-01' },
          { status: 404 },
        ),
      ),
    );

    await renderRoute('/g/missing', { language: 'mk' });

    const alert = await screen.findByRole('alert');
    expect(alert).toHaveTextContent('Оваа теретана не постои или не е достапна.');
    expect(alert).toHaveTextContent('00-abc-01');
    expect(alert).not.toHaveTextContent('server English');
  });

  it('asks the API in the chosen language', async () => {
    let language: string | null = null;
    server.use(
      http.get(gymUrl, ({ request }) => {
        language = request.headers.get('Accept-Language');
        return HttpResponse.json({ id: 'x', slug: 'iron-peak', name: 'Iron Peak', tagline: null, status: 'Active' });
      }),
    );

    await renderRoute('/g/iron-peak', { language: 'mk' });

    await screen.findByRole('heading', { name: 'Iron Peak' });
    expect(language).toBe('mk');
  });
});
