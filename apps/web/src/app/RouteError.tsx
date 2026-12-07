import { useRouteError } from 'react-router';
import { ErrorMessage } from '@/components/ErrorMessage';

/** Shown when a page crashes while rendering or its code chunk fails to download, instead of a blank screen. */
export function RouteError() {
  const error = useRouteError();
  return (
    <div className="mx-auto max-w-lg p-6">
      <ErrorMessage error={error} onRetry={() => window.location.reload()} />
    </div>
  );
}
