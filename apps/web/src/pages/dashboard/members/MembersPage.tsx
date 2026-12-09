import { ChevronLeft, ChevronRight } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, useSearchParams } from 'react-router';
import { useGetMembers } from '@liftarena/shared/api';
import { formatDate, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';

const pageSize = 25;

/**
 * Members (#29): search by name, email or phone, filter by status, 25 per page. Search, status and page live in the URL
 * (?q=ana&status=Suspended&page=2), so the browser's back button and a shared link restore the same list.
 */
export default function MembersPage() {
  const { t, i18n } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const [params, setParams] = useSearchParams();
  const q = params.get('q') ?? '';
  const status = params.get('status') ?? '';
  const page = Math.max(1, Number(params.get('page') ?? 1) || 1);
  const [text, setText] = useState(q);

  // Typing updates the URL after a short pause (one request per pause, not per letter), back to page 1.
  useEffect(() => {
    const timer = setTimeout(() => {
      if (text.trim() !== q) {
        setParams((p) => {
          const next = new URLSearchParams(p);
          if (text.trim()) next.set('q', text.trim());
          else next.delete('q');
          next.delete('page');
          return next;
        }, { replace: true });
      }
    }, 350);
    return () => clearTimeout(timer);
  }, [text, q, setParams]);

  const canRead = access.can('Members.Read');
  const members = useGetMembers(gymId, { search: q || undefined, status: status || undefined, page, pageSize }, { query: { enabled: Boolean(gymId) && canRead, placeholderData: (previous) => previous } });
  const pages = members.data ? Math.max(1, Math.ceil(members.data.totalCount / pageSize)) : 1;
  const goTo = (target: number) =>
    setParams((p) => {
      const next = new URLSearchParams(p);
      next.set('page', String(target));
      return next;
    });

  return (
    <div className="mx-auto max-w-5xl space-y-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('members.title')}</h1>
        <p className="text-muted-foreground">{t('members.hint')}</p>
      </div>
      {access.gym && !access.isPending && !canRead && <p className="text-muted-foreground">{t('settings.notAllowed')}</p>}
      {canRead && (
        <>
          <div className="grid gap-4 sm:grid-cols-[1fr_12rem]">
            <Field id="member-search" label={t('members.search')}>
              <Input id="member-search" type="search" value={text} onChange={(e) => setText(e.target.value)} placeholder={t('members.searchPlaceholder')} />
            </Field>
            <Field id="member-status" label={t('members.status')}>
              <Select
                id="member-status"
                value={status}
                onChange={(e) =>
                  setParams((p) => {
                    const next = new URLSearchParams(p);
                    if (e.target.value) next.set('status', e.target.value);
                    else next.delete('status');
                    next.delete('page');
                    return next;
                  })
                }
              >
                <option value="">{t('members.allStatuses')}</option>
                <option value="Active">{t('members.statuses.Active')}</option>
                <option value="Suspended">{t('members.statuses.Suspended')}</option>
              </Select>
            </Field>
          </div>

          {members.isError && <ErrorMessage error={members.error} onRetry={() => void members.refetch()} />}
          {members.isPending && <Skeleton className="h-64 w-full" />}
          {members.data && (
            <>
              <p className="text-sm text-muted-foreground" aria-live="polite">
                {t('members.count', { count: members.data.totalCount })}
              </p>
              {members.data.items.length === 0 ? (
                <p className="text-muted-foreground">{q || status ? t('members.noMatch') : t('members.none')}</p>
              ) : (
                <div className="overflow-x-auto rounded-lg border bg-surface">
                  <table className="w-full text-sm">
                    <thead className="border-b text-left text-muted-foreground">
                      <tr>
                        <th scope="col" className="px-4 py-2 font-medium">{t('members.name')}</th>
                        <th scope="col" className="hidden px-4 py-2 font-medium sm:table-cell">{t('auth.email')}</th>
                        <th scope="col" className="hidden px-4 py-2 font-medium md:table-cell">{t('auth.phone')}</th>
                        <th scope="col" className="px-4 py-2 font-medium">{t('members.status')}</th>
                        <th scope="col" className="hidden px-4 py-2 font-medium md:table-cell">{t('members.joined')}</th>
                      </tr>
                    </thead>
                    <tbody className="divide-y">
                      {members.data.items.map((m) => (
                        <tr key={m.gymUserId} className="hover:bg-muted">
                          <td className="px-4 py-2">
                            <Link to={`/dashboard/members/${m.gymUserId}`} className="font-medium underline-offset-2 hover:underline">
                              {m.firstName} {m.lastName}
                            </Link>
                          </td>
                          <td className="hidden px-4 py-2 sm:table-cell">{m.email}</td>
                          <td className="hidden px-4 py-2 tabular-nums md:table-cell">{m.phoneNumber}</td>
                          <td className="px-4 py-2">
                            <Badge variant={m.status === 'Active' ? 'success' : 'warning'}>{t(`members.statuses.${m.status}`)}</Badge>
                          </td>
                          <td className="hidden px-4 py-2 md:table-cell">{formatDate(m.joinedAt.slice(0, 10), i18n.language as Language)}</td>
                        </tr>
                      ))}
                    </tbody>
                  </table>
                </div>
              )}
              {pages > 1 && (
                <nav aria-label={t('members.pages')} className="flex items-center justify-between gap-3">
                  <Button variant="outline" size="sm" disabled={page <= 1} onClick={() => goTo(page - 1)}>
                    <ChevronLeft aria-hidden />
                    {t('members.previous')}
                  </Button>
                  <span className="text-sm text-muted-foreground">{t('members.pageOf', { page, pages })}</span>
                  <Button variant="outline" size="sm" disabled={page >= pages} onClick={() => goTo(page + 1)}>
                    {t('members.next')}
                    <ChevronRight aria-hidden />
                  </Button>
                </nav>
              )}
            </>
          )}
        </>
      )}
    </div>
  );
}
