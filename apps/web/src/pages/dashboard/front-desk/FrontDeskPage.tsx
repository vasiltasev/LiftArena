import { QrCode, Search, UserRound } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useGetMembers } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Notice } from '@/components/form';
import { Badge } from '@/components/ui/badge';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';

/**
 * Front desk (#33, design/screens.md): look someone up by name, email or phone and open them to sell an offer, renew,
 * or check details. The QR scanner and the live check-in feed join with check-in (#41).
 */
export default function FrontDeskPage() {
  const { t } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const [text, setText] = useState('');
  const [query, setQuery] = useState('');
  useEffect(() => {
    const timer = setTimeout(() => setQuery(text.trim()), 300);
    return () => clearTimeout(timer);
  }, [text]);
  const results = useGetMembers(gymId, { search: query, pageSize: 8 }, { query: { enabled: Boolean(gymId) && query.length >= 2 && access.can('Members.Read') } });

  return (
    <div className="mx-auto max-w-4xl space-y-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('nav.frontDesk')}</h1>
        <p className="text-muted-foreground">{t('desk.hint')}</p>
      </div>
      <Card>
        <CardHeader>
          <CardTitle>
            <h2 className="text-lg font-semibold">{t('desk.lookup')}</h2>
          </CardTitle>
        </CardHeader>
        <CardContent className="space-y-3">
          <div className="relative">
            <Search aria-hidden className="absolute left-3 top-1/2 size-4 -translate-y-1/2 text-muted-foreground" />
            <Input
              type="search"
              autoFocus
              aria-label={t('desk.lookup')}
              placeholder={t('members.searchPlaceholder')}
              value={text}
              onChange={(e) => setText(e.target.value)}
              className="pl-9"
            />
          </div>
          {results.isError && <ErrorMessage error={results.error} />}
          {query.length >= 2 && results.data?.items.length === 0 && <p className="text-sm text-muted-foreground">{t('members.noMatch')}</p>}
          {results.data && results.data.items.length > 0 && (
            <ul className="divide-y rounded-lg border">
              {results.data.items.map((m) => (
                <li key={m.gymUserId}>
                  <Link to={`/dashboard/members/${m.gymUserId}`} className="flex items-center justify-between gap-3 px-4 py-3 hover:bg-muted">
                    <span className="flex items-center gap-3">
                      <UserRound aria-hidden className="size-5 text-muted-foreground" />
                      <span>
                        <span className="block font-medium">
                          {m.firstName} {m.lastName}
                        </span>
                        <span className="block text-sm text-muted-foreground">
                          {m.phoneNumber} · {m.email}
                        </span>
                      </span>
                    </span>
                    {m.status !== 'Active' && <Badge variant="warning">{t(`members.statuses.${m.status}`)}</Badge>}
                  </Link>
                </li>
              ))}
            </ul>
          )}
        </CardContent>
      </Card>
      <Notice icon={<QrCode />}>
        <p>{t('desk.scannerLater')}</p>
      </Notice>
    </div>
  );
}
