import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Minus, Plus, Printer } from 'lucide-react';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  closeDrawer,
  createSale,
  openDrawer,
  refundSale,
  useGetCurrentDrawer,
  useGetDrawerReport,
  useGetProducts,
  useGetMembers,
  useGetSales,
  type MemberListItem,
  type SaleMethod,
  type DrawerResponse,
  type ProductSaleResponse,
} from '@liftarena/shared/api';
import { formatDateTime, formatMoney, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field } from '@/components/form';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';

const zone = () => Intl.DateTimeFormat().resolvedOptions().timeZone;
const mkd = (denars: string) => ({ amount: Math.round(Number(denars) * 100), currency: 'MKD' });
const refresh = (client: ReturnType<typeof useQueryClient>) =>
  void client.invalidateQueries({ predicate: (q) => /\/(sales|stock|cash-drawers)/.test(String(q.queryKey[0])) });

/**
 * The till (#51, flow 11): tap products, choose cash, the gym's own card terminal or the member's saved card (#204),
 * charge. Cash needs the open drawer; a saved card needs the member, found by name.
 * The receipt says it isn't a fiscal receipt. Below, today's sales; Owners and Managers can refund one.
 */
export function Till({ gymId, locationId, canRefund }: { gymId: string; locationId: string; canRefund: boolean }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const client = useQueryClient();
  const products = useGetProducts(gymId);
  const sales = useGetSales(gymId, { locationId });
  const drawer = useGetCurrentDrawer(gymId, { locationId });
  const [cart, setCart] = useState<Record<string, number>>({});
  const [method, setMethod] = useState<SaleMethod>('Cash');
  const [key, setKey] = useState(() => crypto.randomUUID());
  const [receipt, setReceipt] = useState<ProductSaleResponse | null>(null);
  const [member, setMember] = useState<MemberListItem | null>(null);
  const [query, setQuery] = useState('');
  const found = useGetMembers(gymId, { search: query, pageSize: 5 }, { query: { enabled: method === 'CardOnFile' && !member && query.trim().length >= 2 } });
  const lines = Object.entries(cart).filter(([, q]) => q > 0);
  const priceOf = (id: string) => products.data?.find((p) => p.id === id)?.price.amount ?? 0;
  const total = lines.reduce((sum, [id, q]) => sum + priceOf(id) * q, 0);
  const drawerOpen = Boolean(drawer.data);
  const sell = useMutation({
    mutationFn: () =>
      createSale(gymId, { locationId, gymUserId: method === 'CardOnFile' ? (member?.gymUserId ?? null) : null, method, lines: lines.map(([productId, quantity]) => ({ productId, quantity })) }, { headers: { 'Idempotency-Key': key } }),
    onSuccess: (sale) => {
      setReceipt(sale);
      setCart({});
      setKey(crypto.randomUUID()); // the next sale is a new one
      setMember(null);
      setQuery('');
      refresh(client);
    },
  });
  const refund = useMutation({ mutationFn: (id: string) => refundSale(gymId, id), onSuccess: () => refresh(client) });
  const add = (id: string, by: number) => setCart((c) => ({ ...c, [id]: Math.max(0, (c[id] ?? 0) + by) }));

  return (
    <div className="space-y-4">
      <div className="grid gap-4 lg:grid-cols-[1fr_20rem]">
        <div className="grid grid-cols-2 gap-2 sm:grid-cols-3">
          {(products.data ?? []).map((p) => (
            <button key={p.id} type="button" onClick={() => add(p.id, 1)} className="min-h-20 rounded-lg border p-3 text-left hover:bg-muted">
              <span className="block font-medium">{p.name}</span>
              <span className="block text-sm text-muted-foreground">{formatMoney(p.price, language)}</span>
            </button>
          ))}
          {products.isSuccess && products.data.length === 0 && <p className="text-muted-foreground">{t('sales.noProducts')}</p>}
        </div>
        <Card>
          <CardHeader>
            <CardTitle>{t('sales.cart')}</CardTitle>
          </CardHeader>
          <CardContent className="space-y-3">
            {lines.length === 0 && <p className="text-sm text-muted-foreground">{t('sales.tapProducts')}</p>}
            {lines.map(([id, quantity]) => (
              <div key={id} className="flex items-center gap-2 text-sm">
                <span className="flex-1">{products.data?.find((p) => p.id === id)?.name}</span>
                <Button size="icon" variant="ghost" aria-label={t('sales.less')} onClick={() => add(id, -1)}>
                  <Minus className="size-4" />
                </Button>
                <span className="w-6 text-center tabular-nums">{quantity}</span>
                <Button size="icon" variant="ghost" aria-label={t('sales.more')} onClick={() => add(id, 1)}>
                  <Plus className="size-4" />
                </Button>
              </div>
            ))}
            <div className="flex justify-between font-semibold">
              <span>{t('sales.total')}</span>
              <span>{formatMoney({ amount: total, currency: 'MKD' }, language)}</span>
            </div>
            <div className="flex gap-2" role="radiogroup" aria-label={t('sales.method')}>
              {(['Cash', 'Card', 'CardOnFile'] as const).map((m) => (
                <Button key={m} role="radio" aria-checked={method === m} variant={method === m ? 'default' : 'secondary'} onClick={() => setMethod(m)}>
                  {t(`sales.methods.${m}`)}
                </Button>
              ))}
            </div>
            {method === 'Cash' && drawer.isSuccess && !drawerOpen && <p className="text-sm text-warning-text">{t('sales.openDrawerFirst')}</p>}
            {method === 'CardOnFile' &&
              (member ? (
                <div className="flex items-center justify-between gap-2 text-sm">
                  <span>{t('sales.chargedTo', { name: `${member.firstName} ${member.lastName}` })}</span>
                  <Button size="sm" variant="ghost" onClick={() => setMember(null)}>
                    {t('sales.changeMember')}
                  </Button>
                </div>
              ) : (
                <div className="space-y-1">
                  <Field id="till-member" label={t('sales.whoseCard')}>
                    <Input id="till-member" value={query} onChange={(e) => setQuery(e.target.value)} placeholder={t('sales.searchMember')} autoComplete="off" />
                  </Field>
                  {(found.data?.items ?? []).map((m) => (
                    <button key={m.gymUserId} type="button" className="block w-full rounded-md px-2 py-1.5 text-left text-sm hover:bg-muted" onClick={() => setMember(m)}>
                      {m.firstName} {m.lastName} <span className="text-muted-foreground">{m.email}</span>
                    </button>
                  ))}
                </div>
              ))}
            {sell.isError && <ErrorMessage error={sell.error} />}
            <Button className="w-full" disabled={lines.length === 0 || sell.isPending || (method === 'Cash' && !drawerOpen) || (method === 'CardOnFile' && !member)} onClick={() => sell.mutate()}>
              {t('sales.charge', { total: formatMoney({ amount: total, currency: 'MKD' }, language) })}
            </Button>
          </CardContent>
        </Card>
      </div>

      {receipt && (
        <Card className="print:shadow-none" aria-label={t('sales.receipt')}>
          <CardContent className="space-y-2 pt-6 text-sm">
            <div className="font-semibold">{t('sales.receipt')}</div>
            <div className="text-muted-foreground">{formatDateTime(receipt.soldAt, language, zone())}</div>
            {receipt.lines.map((l) => (
              <div key={l.productId} className="flex justify-between">
                <span>{`${l.quantity} × ${l.name}`}</span>
                <span>{formatMoney(l.lineTotal, language)}</span>
              </div>
            ))}
            <div className="flex justify-between font-semibold">
              <span>{t('sales.total')} · {t(`sales.methods.${receipt.method}`)}</span>
              <span>{formatMoney(receipt.total, language)}</span>
            </div>
            <div className="font-medium">Не е фискална сметка / Not a fiscal receipt</div>
            <Button variant="secondary" className="print:hidden" onClick={() => window.print()}>
              <Printer aria-hidden className="size-4" />
              {t('sales.print')}
            </Button>
          </CardContent>
        </Card>
      )}

      {(sales.data ?? []).length > 0 && (
        <Card className="overflow-hidden p-0">
          <ul className="divide-y" aria-label={t('sales.recent')}>
            {(sales.data ?? []).map((s) => (
              <li key={s.id} className="flex flex-wrap items-center gap-3 px-4 py-2 text-sm">
                <span className="flex-1">
                  {formatDateTime(s.soldAt, language, zone())} · {s.lines.map((l) => `${l.quantity} × ${l.name}`).join(', ')}
                </span>
                <span>{formatMoney(s.total, language)}</span>
                {s.status === 'Refunded' ? (
                  <Badge>{t('sales.refunded')}</Badge>
                ) : (
                  canRefund && (
                    <Button variant="ghost" disabled={refund.isPending} onClick={() => refund.mutate(s.id)}>
                      {t('sales.refund')}
                    </Button>
                  )
                )}
              </li>
            ))}
          </ul>
        </Card>
      )}
      {refund.isError && <ErrorMessage error={refund.error} />}
    </div>
  );
}

/**
 * The cash drawer (#52): open with the starting cash, see the cash expected so far, close by counting; the difference
 * shows a shortfall or surplus. Owners and Managers see the closed shifts.
 */
export function Drawer({ gymId, locationId, canSeeReport }: { gymId: string; locationId: string; canSeeReport: boolean }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const client = useQueryClient();
  const drawer = useGetCurrentDrawer(gymId, { locationId });
  // 204 when no drawer is open: the generated type says void | DrawerResponse.
  const current = (drawer.data || null) as DrawerResponse | null;
  const report = useGetDrawerReport(gymId, { locationId }, { query: { enabled: canSeeReport } });
  const [opening, setOpening] = useState('');
  const [counted, setCounted] = useState('');
  const [notes, setNotes] = useState('');
  const open = useMutation({ mutationFn: () => openDrawer(gymId, { locationId, openingCash: mkd(opening) }), onSuccess: () => (setOpening(''), refresh(client)) });
  const close = useMutation({
    mutationFn: () => closeDrawer(gymId, current!.id, { countedCash: mkd(counted), notes: notes || null }),
    onSuccess: () => (setCounted(''), setNotes(''), refresh(client)),
  });
  const money = (amount: { amount: number; currency: string } | null | undefined) => (amount ? formatMoney(amount, language) : '—');

  return (
    <div className="space-y-4">
      {close.data && (
        <p className={close.data.difference?.amount === 0 ? 'text-success-text' : 'text-warning-text'}>
          {t('sales.closedWith', { difference: money(close.data.difference) })}
        </p>
      )}
      {drawer.isSuccess && !current && (
        <Card>
          <CardHeader>
            <CardTitle>{t('sales.openDrawer')}</CardTitle>
          </CardHeader>
          <CardContent className="flex items-end gap-2">
            <Field id="opening-cash" label={t('sales.openingCash')}>
              <Input id="opening-cash" type="number" min={0} value={opening} onChange={(e) => setOpening(e.target.value)} />
            </Field>
            <Button disabled={opening === '' || open.isPending} onClick={() => open.mutate()}>
              {t('sales.openDrawer')}
            </Button>
          </CardContent>
        </Card>
      )}
      {open.isError && <ErrorMessage error={open.error} />}
      {current && (
        <Card>
          <CardHeader>
            <CardTitle>{t('sales.drawerOpenSince', { time: formatDateTime(current.openedAt, language, zone()) })}</CardTitle>
          </CardHeader>
          <CardContent className="space-y-3">
            <dl className="grid grid-cols-2 gap-1 text-sm">
              <dt>{t('sales.openingCash')}</dt>
              <dd className="text-right">{money(current.openingCash)}</dd>
              <dt>{t('sales.cashSales')}</dt>
              <dd className="text-right">{money(current.cashSales)}</dd>
              <dt>{t('sales.cashRefunds')}</dt>
              <dd className="text-right">{money(current.cashRefunds)}</dd>
              <dt className="font-semibold">{t('sales.expectedCash')}</dt>
              <dd className="text-right font-semibold">{money(current.expectedCash)}</dd>
            </dl>
            <div className="grid gap-2 sm:grid-cols-2">
              <Field id="counted-cash" label={t('sales.countedCash')}>
                <Input id="counted-cash" type="number" min={0} value={counted} onChange={(e) => setCounted(e.target.value)} />
              </Field>
              <Field id="drawer-notes" label={t('sales.notes')} optional>
                <Input id="drawer-notes" value={notes} onChange={(e) => setNotes(e.target.value)} />
              </Field>
            </div>
            {close.isError && <ErrorMessage error={close.error} />}
            <Button disabled={counted === '' || close.isPending} onClick={() => close.mutate()}>
              {t('sales.closeDrawer')}
            </Button>
          </CardContent>
        </Card>
      )}
      {canSeeReport && (report.data ?? []).length > 0 && (
        <Card className="overflow-hidden p-0">
          <table className="w-full text-sm" aria-label={t('sales.shifts')}>
            <thead className="text-left text-muted-foreground">
              <tr>
                <th className="px-4 py-2 font-medium">{t('sales.closedAt')}</th>
                <th className="px-4 py-2 text-right font-medium">{t('sales.expectedCash')}</th>
                <th className="px-4 py-2 text-right font-medium">{t('sales.countedCash')}</th>
                <th className="px-4 py-2 text-right font-medium">{t('sales.difference')}</th>
              </tr>
            </thead>
            <tbody className="divide-y">
              {(report.data ?? []).map((d) => (
                <tr key={d.id}>
                  <td className="px-4 py-2">
                    {d.closedAt ? formatDateTime(d.closedAt, language, zone()) : ''}
                    {d.notes && <div className="text-muted-foreground">{d.notes}</div>}
                  </td>
                  <td className="px-4 py-2 text-right">{money(d.expectedCash)}</td>
                  <td className="px-4 py-2 text-right">{money(d.countedCash)}</td>
                  <td className={`px-4 py-2 text-right ${d.difference?.amount ? 'text-warning-text' : ''}`}>{money(d.difference)}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </Card>
      )}
    </div>
  );
}
