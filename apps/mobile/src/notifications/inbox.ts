import { useInfiniteQuery, useMutation, useQueryClient } from '@tanstack/react-query';
import { getGetMyNotificationsQueryKey, getMyNotifications, readAllNotifications, readNotification, useGetMyUnreadCount } from '@liftarena/shared/api';

/** The inbox for one gym, newest first, older pages by cursor (#171). Live hints refetch it (`/me/notifications`). */
export function useInbox(gymId: string | undefined) {
  return useInfiniteQuery({
    queryKey: [...getGetMyNotificationsQueryKey({ gymId }), 'pages'],
    queryFn: ({ pageParam }) => getMyNotifications({ gymId, limit: 20, cursor: pageParam }),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: (page) => page.nextCursor ?? undefined,
    enabled: Boolean(gymId),
  });
}

export function useUnreadCount(gymId: string | undefined): number {
  return useGetMyUnreadCount({ gymId }, { query: { enabled: Boolean(gymId) } }).data?.count ?? 0;
}

export function useMarkRead(gymId: string | undefined) {
  const queryClient = useQueryClient();
  const refresh = () => queryClient.invalidateQueries({ predicate: (q) => String(q.queryKey[0]).startsWith('/api/v1/me/notifications') });
  return {
    one: useMutation({ mutationFn: (id: string) => readNotification(id), onSuccess: refresh }),
    all: useMutation({ mutationFn: () => readAllNotifications({ gymId }), onSuccess: refresh }),
  };
}
