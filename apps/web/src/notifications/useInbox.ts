import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { getGetMyNotificationsQueryKey, getMyNotifications, readAllNotifications, readNotification, useGetMyUnreadCount } from '@liftarena/shared/api';

/** The inbox for one gym, newest first, older pages by cursor (#171). Live hints refetch it (`/me/notifications`). */
export function useInbox(gymId: string | undefined, limit = 20) {
  return useInfiniteQuery({
    queryKey: [...getGetMyNotificationsQueryKey({ gymId }), 'pages', limit],
    queryFn: ({ pageParam }) => getMyNotifications({ gymId, limit, cursor: pageParam }),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (page) => page.nextCursor ?? undefined,
    enabled: Boolean(gymId),
  });
}

export function useUnreadCount(gymId: string | undefined): number {
  return useGetMyUnreadCount({ gymId }, { query: { enabled: Boolean(gymId) } }).data?.count ?? 0;
}

/** Mark one / all read, then refresh everything under `/me/notifications` (list and count). */
export function useMarkRead(gymId: string | undefined) {
  const queryClient = useQueryClient();
  const refresh = () => queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith('/api/v1/me/notifications') });
  return {
    one: useMutation({ mutationFn: (id: string) => readNotification(id), onSuccess: refresh }),
    all: useMutation({ mutationFn: () => readAllNotifications({ gymId }), onSuccess: refresh }),
  };
}

/** Notification links are written for the app (`class/{id}`, `members`, ...); the dashboard has pages for some. */
export function webLinkFor(link: string | null | undefined): string | null {
  if (!link) return null;
  const [kind, id] = link.split('/');
  if (kind === 'class' && id) return `/dashboard/schedule/sessions/${id}`;
  if (kind === 'membership' || kind === 'members') return '/dashboard/members';
  if (kind === 'subscription') return '/dashboard/settings/subscription';
  return null;
}
