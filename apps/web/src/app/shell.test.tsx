import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { liftArenaBranding } from '@liftarena/shared/theme';
import { accountApi, signedIn } from '@/test/fixtures';
import { renderRoute } from '@/test/render';
import { server } from '@/test/server';

describe('app shell', () => {
  it('switches language: text, <html lang> and the saved choice', async () => {
    const user = userEvent.setup();
    await renderRoute('/');
    expect(await screen.findByRole('heading', { name: 'Run your gym in one place' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'mk' }));

    expect(await screen.findByRole('heading', { name: 'Водете ја теретаната на едно место' })).toBeInTheDocument();
    expect(document.documentElement.lang).toBe('mk');
    expect(localStorage.getItem('liftarena.language')).toBe('mk');
  });

  it('applies the brand and mode as CSS variables on <html>', async () => {
    const user = userEvent.setup();
    await renderRoute('/');
    const root = document.documentElement;

    await waitFor(() => expect(root.style.getPropertyValue('--brand-primary').toUpperCase()).toBe(liftArenaBranding.primaryColor));

    await user.click(await screen.findByRole('button', { name: 'Dark' }));

    expect(root.dataset.theme).toBe('dark');
    expect(root.style.getPropertyValue('--color-bg-canvas')).toBe('#09090B');
    expect(localStorage.getItem('liftarena.theme')).toBe('dark');
  });

  it('shows translated field errors from the shared Zod schema', async () => {
    const user = userEvent.setup();
    await renderRoute('/sign-in');

    await user.click(await screen.findByRole('button', { name: 'Sign in' }));

    expect(await screen.findByText('Enter a valid email address.')).toBeInTheDocument();
    expect(screen.getByText('This field is required.')).toBeInTheDocument();
  });

  it('marks the current dashboard section', async () => {
    signedIn();
    server.use(...accountApi());
    await renderRoute('/dashboard/members');
    expect(await screen.findByRole('heading', { name: 'Members' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Members' })).toHaveAttribute('aria-current', 'page');
  });

  it('shows the not-found page for unknown URLs', async () => {
    await renderRoute('/no-such-page');
    expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeInTheDocument();
  });
});
