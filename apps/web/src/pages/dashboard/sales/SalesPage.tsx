import { useMutation, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import {
  createProduct,
  createProductCategory,
  recordStockMovement,
  useGetLocations,
  useGetProductCategories,
  useGetProducts,
  useGetStock,
  type StockReason,
} from '@liftarena/shared/api';
import { formatMoney, type Language } from '@liftarena/shared/format';
import { ErrorMessage } from '@/components/ErrorMessage';
import { Field, Select } from '@/components/form';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardHeader, CardTitle } from '@/components/ui/card';
import { Input } from '@/components/ui/input';
import { useGymAccess } from '@/gym/useGymAccess';
import { Drawer, Till } from './Till';

type Tab = 'till' | 'drawer' | 'stock' | 'products';

const refresh = (client: ReturnType<typeof useQueryClient>) =>
  void client.invalidateQueries({ predicate: (q) => /\/(products|product-categories|stock)/.test(String(q.queryKey[0])) });

/**
 * Sales (#50): the products the desk sells and their stock per location. Owners and Managers keep the list and record
 * damaged items or corrections; the desk sees the stock of its locations and records deliveries.
 */
export default function SalesPage() {
  const { t } = useTranslation();
  const access = useGymAccess();
  const gymId = access.gym?.gymId ?? '';
  const [tab, setTab] = useState<Tab>('till');
  const locations = (useGetLocations(gymId, { query: { enabled: Boolean(gymId) } }).data ?? []).filter((l) => l.isActive && access.canActAt(l.id));
  const [picked, setPicked] = useState('');
  const locationId = picked || locations[0]?.id || '';

  if (!access.isPending && !access.can('Sales.Use')) {
    return <p className="text-muted-foreground">{t('sales.notAllowed')}</p>;
  }

  return (
    <div className="mx-auto max-w-5xl space-y-4">
      <h1 className="font-heading text-2xl font-bold">{t('nav.sales')}</h1>
      <div className="flex gap-2" role="tablist">
        {(['till', 'drawer', 'stock', 'products'] as const).map((key) => (
          <Button key={key} role="tab" aria-selected={tab === key} variant={tab === key ? 'default' : 'secondary'} onClick={() => setTab(key)}>
            {t(`sales.tabs.${key}`)}
          </Button>
        ))}
      </div>
      {(tab === 'till' || tab === 'drawer') && locations.length > 1 && (
        <Field id="till-location" label={t('sales.location')}>
          <Select id="till-location" value={locationId} onChange={(e) => setPicked(e.target.value)}>
            {locations.map((l) => (
              <option key={l.id} value={l.id}>
                {l.name}
              </option>
            ))}
          </Select>
        </Field>
      )}
      {(tab === 'till' || tab === 'drawer') && !locationId && <p className="text-muted-foreground">{t('sales.noLocation')}</p>}
      {gymId && tab === 'till' && locationId && <Till gymId={gymId} locationId={locationId} canRefund={access.can('Products.Manage')} />}
      {gymId && tab === 'drawer' && locationId && <Drawer gymId={gymId} locationId={locationId} canSeeReport={access.can('Products.Manage')} />}
      {gymId && tab === 'stock' && <Stock gymId={gymId} canManage={access.can('Products.Manage')} />}
      {gymId && tab === 'products' && <Products gymId={gymId} canManage={access.can('Products.Manage')} />}
    </div>
  );
}

function Products({ gymId, canManage }: { gymId: string; canManage: boolean }) {
  const { t, i18n } = useTranslation();
  const language = i18n.language as Language;
  const client = useQueryClient();
  const products = useGetProducts(gymId, { includeArchived: true });
  const categories = useGetProductCategories(gymId);
  const [form, setForm] = useState({ name: '', price: '', categoryId: '', trackStock: true, threshold: '' });
  const [category, setCategory] = useState('');
  const add = useMutation({
    mutationFn: () =>
      createProduct(gymId, {
        name: form.name,
        price: { amount: Math.round(Number(form.price) * 100), currency: 'MKD' },
        categoryId: form.categoryId || null,
        trackStock: form.trackStock,
        lowStockThreshold: form.trackStock && form.threshold ? Number(form.threshold) : null,
        isActive: true,
      }),
    onSuccess: () => (setForm({ name: '', price: '', categoryId: '', trackStock: true, threshold: '' }), refresh(client)),
  });
  const addCategory = useMutation({ mutationFn: () => createProductCategory(gymId, { name: category, isActive: true }), onSuccess: () => (setCategory(''), refresh(client)) });
  const categoryName = (id: string | null) => categories.data?.find((c) => c.id === id)?.name ?? '';

  return (
    <div className="space-y-4">
      {products.isError && <ErrorMessage error={products.error} onRetry={() => void products.refetch()} />}
      {products.isSuccess && products.data.length === 0 && <p className="text-muted-foreground">{t('sales.noProducts')}</p>}
      {(products.data ?? []).length > 0 && (
        <Card className="overflow-hidden p-0">
          <table className="w-full text-sm">
            <thead className="text-left text-muted-foreground">
              <tr>
                <th className="px-4 py-2 font-medium">{t('sales.product')}</th>
                <th className="px-4 py-2 font-medium">{t('sales.category')}</th>
                <th className="px-4 py-2 text-right font-medium">{t('sales.price')}</th>
                <th className="px-4 py-2 font-medium">{t('sales.stock')}</th>
              </tr>
            </thead>
            <tbody className="divide-y">
              {(products.data ?? []).map((p) => (
                <tr key={p.id} className={p.isActive ? '' : 'text-muted-foreground'}>
                  <td className="px-4 py-2">{p.name}</td>
                  <td className="px-4 py-2">{categoryName(p.categoryId)}</td>
                  <td className="px-4 py-2 text-right">{formatMoney(p.price, language)}</td>
                  <td className="px-4 py-2">
                    {p.trackStock ? t('sales.counted', { threshold: p.lowStockThreshold ?? '—' }) : t('sales.notCounted')}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </Card>
      )}
      {canManage && (
        <Card>
          <CardHeader>
            <CardTitle>{t('sales.addProduct')}</CardTitle>
          </CardHeader>
          <CardContent className="grid gap-3 sm:grid-cols-2">
            <Field id="product-name" label={t('sales.product')}>
              <Input id="product-name" value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} />
            </Field>
            <Field id="product-price" label={t('sales.priceDenars')}>
              <Input id="product-price" type="number" min={0} value={form.price} onChange={(e) => setForm({ ...form, price: e.target.value })} />
            </Field>
            <Field id="product-category" label={t('sales.category')} optional>
              <Select id="product-category" value={form.categoryId} onChange={(e) => setForm({ ...form, categoryId: e.target.value })}>
                <option value="">—</option>
                {(categories.data ?? []).map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
              </Select>
            </Field>
            <Field id="product-threshold" label={t('sales.threshold')} optional>
              <Input id="product-threshold" type="number" min={0} disabled={!form.trackStock} value={form.threshold} onChange={(e) => setForm({ ...form, threshold: e.target.value })} />
            </Field>
            <label className="flex items-center gap-2 text-sm">
              <input type="checkbox" checked={form.trackStock} onChange={(e) => setForm({ ...form, trackStock: e.target.checked })} />
              {t('sales.trackStock')}
            </label>
            <div className="sm:col-span-2">
              {add.isError && <ErrorMessage error={add.error} />}
              <Button disabled={!form.name.trim() || form.price === '' || add.isPending} onClick={() => add.mutate()}>
                {t('sales.addProduct')}
              </Button>
            </div>
            <div className="flex items-end gap-2 sm:col-span-2">
              <Field id="category-name" label={t('sales.newCategory')} optional>
                <Input id="category-name" value={category} onChange={(e) => setCategory(e.target.value)} />
              </Field>
              <Button variant="secondary" disabled={!category.trim() || addCategory.isPending} onClick={() => addCategory.mutate()}>
                {t('sales.addCategory')}
              </Button>
            </div>
          </CardContent>
        </Card>
      )}
    </div>
  );
}

function Stock({ gymId, canManage }: { gymId: string; canManage: boolean }) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const access = useGymAccess();
  const locations = (useGetLocations(gymId).data ?? []).filter((l) => l.isActive && access.canActAt(l.id));
  const [picked, setPicked] = useState('');
  const locationId = picked || locations[0]?.id || '';
  const stock = useGetStock(gymId, { locationId }, { query: { enabled: Boolean(locationId) } });
  const [move, setMove] = useState<{ productId: string; quantity: string; reason: StockReason }>({ productId: '', quantity: '', reason: 'Delivery' });
  const record = useMutation({
    mutationFn: () => {
      const quantity = Number(move.quantity);
      const delta = move.reason === 'Damaged' ? -Math.abs(quantity) : move.reason === 'Delivery' ? Math.abs(quantity) : quantity;
      return recordStockMovement(gymId, { productId: move.productId, locationId, delta, reason: move.reason, note: null });
    },
    onSuccess: () => (setMove({ ...move, quantity: '' }), refresh(client)),
  });

  if (locations.length === 0) {
    return <p className="text-muted-foreground">{t('sales.noLocation')}</p>;
  }

  return (
    <div className="space-y-4">
      {locations.length > 1 && (
        <Field id="stock-location" label={t('sales.location')}>
          <Select id="stock-location" value={locationId} onChange={(e) => setPicked(e.target.value)}>
            {locations.map((l) => (
              <option key={l.id} value={l.id}>
                {l.name}
              </option>
            ))}
          </Select>
        </Field>
      )}
      {stock.isError && <ErrorMessage error={stock.error} onRetry={() => void stock.refetch()} />}
      {stock.isSuccess && stock.data.length === 0 && <p className="text-muted-foreground">{t('sales.noCounted')}</p>}
      {(stock.data ?? []).length > 0 && (
        <Card className="overflow-hidden p-0">
          <table className="w-full text-sm">
            <tbody className="divide-y">
              {(stock.data ?? []).map((r) => (
                <tr key={r.productId}>
                  <td className="px-4 py-2">{r.name}</td>
                  <td className="px-4 py-2 text-right tabular-nums">{r.quantity}</td>
                  <td className="w-32 px-4 py-2">{r.low && <Badge variant="warning">{t('sales.low')}</Badge>}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </Card>
      )}
      {(stock.data ?? []).length > 0 && (
        <Card>
          <CardHeader>
            <CardTitle>{t('sales.recordMovement')}</CardTitle>
          </CardHeader>
          <CardContent className="grid gap-3 sm:grid-cols-3">
            <Field id="move-product" label={t('sales.product')}>
              <Select id="move-product" value={move.productId} onChange={(e) => setMove({ ...move, productId: e.target.value })}>
                <option value="">—</option>
                {(stock.data ?? []).map((r) => (
                  <option key={r.productId} value={r.productId}>
                    {r.name}
                  </option>
                ))}
              </Select>
            </Field>
            <Field id="move-reason" label={t('sales.reason')}>
              <Select id="move-reason" value={move.reason} onChange={(e) => setMove({ ...move, reason: e.target.value as StockReason })}>
                <option value="Delivery">{t('sales.reasons.Delivery')}</option>
                {canManage && <option value="Damaged">{t('sales.reasons.Damaged')}</option>}
                {canManage && <option value="Correction">{t('sales.reasons.Correction')}</option>}
              </Select>
            </Field>
            <Field id="move-quantity" label={move.reason === 'Correction' ? t('sales.correctionHint') : t('sales.quantity')}>
              <Input id="move-quantity" type="number" value={move.quantity} onChange={(e) => setMove({ ...move, quantity: e.target.value })} />
            </Field>
            <div className="sm:col-span-3">
              {record.isError && <ErrorMessage error={record.error} />}
              <Button disabled={!move.productId || !Number(move.quantity) || record.isPending} onClick={() => record.mutate()}>
                {t('sales.save')}
              </Button>
            </div>
          </CardContent>
        </Card>
      )}
    </div>
  );
}
