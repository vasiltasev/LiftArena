import { Navigate, Outlet, useLocation } from 'react-router';
import { useIsSignedIn } from './useAuth';

/**
 * Route guard for pages that need a signed-in user. Signed-out visitors go to the sign-in page, which returns them
 * here afterwards (`?next=`). This only decides what to show; the API checks the token on every request anyway.
 */
export function RequireAuth() {
  const signedIn = useIsSignedIn();
  const location = useLocation();

  if (!signedIn) {
    const next = `${location.pathname}${location.search}`;
    return <Navigate to={`/sign-in?next=${encodeURIComponent(next)}`} replace />;
  }

  return <Outlet />;
}

/** Only same-site paths are followed after sign-in, so a crafted link can't send people to another website. */
export function safeNext(next: string | null, fallback: string): string {
  return next && next.startsWith('/') && !next.startsWith('//') && !next.startsWith('/\\') ? next : fallback;
}
