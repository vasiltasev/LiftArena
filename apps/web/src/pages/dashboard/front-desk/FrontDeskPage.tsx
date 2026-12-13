import { MapPin, Search, UserRound } from 'lucide-react';
import { useEffect, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useGetMembers } from '@liftarena/shared/api';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Skeleton } from '@/components/Skeleton';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';
import { CheckInFeed } from './CheckInFeed';
import { CheckInResultCard } from './CheckInResultCard';
import { useDeskSetup } from './deskLocation';
import { NoDeskLocation } from './NoDeskLocation';
import { Scanner, useDeskCheckIn } from './Scanner';

/**
 * Front desk (#33, #41, #43, design/screens.md): scan members in (camera or USB scanner), check someone in by name when
 * their phone is dead, look people up to sell or renew, and watch the feed and how many are in. The desk works at one
 * location at a time (remembered on this computer).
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
  const desk = useDeskSetup();
  const canScan = access.can('CheckIns.Scan');
  const checkIn = useDeskCheckIn(gymId, desk.location?.id, desk.service?.id);
  const results = useGetMembers(gymId, { search: query, pageSize: 8 }, { query: { enabled: Boolean(gymId) && query.length >= 2 && access.can('Members.Read') } });

  return (
    <div className="mx-auto max-w-4xl space-y-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('nav.frontDesk')}</h1>
        <p className="text-muted-foreground">{t('desk.hint')}</p>
      </div>
      {canScan && desk.isPending && <Skeleton className="h-40 w-full" />}
      {canScan && !desk.isPending && !desk.location && <NoDeskLocation gymHasOpenLocation={desk.gymHasOpenLocation} />}
      {canScan && desk.location && (
        <>
          <div className="flex flex-wrap items-end gap-4">
            <label className="space-y-1 text-sm">
              <span className="flex items-center gap-1 font-medium">
                <MapPin aria-hidden className="size-4" />
                {t('checkin.deskLocation')}
              </span>
              <select
                className="block h-9 rounded-md border border-input bg-transparent px-3"
                value={desk.location.id}
                onChange={(e) => desk.chooseLocation(e.target.value)}
              >
                {desk.locations.map((l) => (
                  <option key={l.id} value={l.id}>
                    {l.name}
                  </option>
                ))}
              </select>
            </label>
            {desk.services.length > 1 && desk.service && (
              <label className="space-y-1 text-sm">
                <span className="font-medium">{t('checkin.service')}</span>
                <select
                  className="block h-9 rounded-md border border-input bg-transparent px-3"
                  value={desk.service.id}
                  onChange={(e) => desk.chooseService(e.target.value)}
                >
                  {desk.services.map((sv) => (
                    <option key={sv.id} value={sv.id}>
                      {sv.name}
                    </option>
                  ))}
                </select>
              </label>
            )}
          </div>
          {desk.services.length === 0 && <p className="text-sm text-warning-text">{t('checkin.reasons.NoAccessService')}</p>}
          <Card>
            <CardHeader>
              <CardTitle>
                <h2 className="text-lg font-semibold">{t('checkin.scanTitle')}</h2>
              </CardTitle>
            </CardHeader>
            <CardContent className="space-y-4">
              <Scanner onCode={(code) => checkIn.scan.mutate(code)} busy={checkIn.scan.isPending} />
              {checkIn.error && <ErrorMessage error={checkIn.error} />}
              {checkIn.result && <CheckInResultCard result={checkIn.result} />}
            </CardContent>
          </Card>
        </>
      )}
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
              autoFocus={!canScan} // one autofocus per page: at a scanning desk the code field has it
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
                <li key={m.gymUserId} className="flex items-center gap-2 pr-3">
                  <Link to={`/dashboard/members/${m.gymUserId}`} className="flex flex-1 items-center justify-between gap-3 px-4 py-3 hover:bg-muted">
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
                  {canScan && desk.location && (
                    <Button
                      size="sm"
                      variant="outline"
                      disabled={checkIn.manual.isPending}
                      onClick={() => checkIn.manual.mutate(m.gymUserId)}
                      aria-label={t('checkin.checkInPerson', { name: `${m.firstName} ${m.lastName}` })}
                    >
                      {t('checkin.checkIn')}
                    </Button>
                  )}
                </li>
              ))}
            </ul>
          )}
        </CardContent>
      </Card>
      {canScan && desk.location && <CheckInFeed gymId={gymId} locationId={desk.location.id} timeZone={desk.location.timeZone} />}
    </div>
  );
}
