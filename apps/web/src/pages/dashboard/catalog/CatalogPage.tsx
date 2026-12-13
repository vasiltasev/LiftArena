import { useTranslation } from 'react-i18next';
import { useSearchParams } from 'react-router';
import { useGymAccess } from '@/gym/useGymAccess';
import { cn } from 'cn';
import { ClassTypesPanel } from './ClassTypesPanel';
import { OffersPanel } from './OffersPanel';
import { PromoCodesPanel } from './PromoCodesPanel';
import { ServicesPanel } from './ServicesPanel';

/**
 * Catalog (#30, #31, #35, #120): services (what the gym provides), offers (what members buy), promo codes and class types. The tab is in the URL
 * (?tab=services), so a link or a reload opens the same one.
 */
export default function CatalogPage() {
  const { t } = useTranslation();
  const access = useGymAccess();
  const [params, setParams] = useSearchParams();
  const requested = params.get('tab');
  const canManagePromos = access.can('Catalog.Manage');
  const tabs = [
    'offers',
    'services',
    ...(access.can('Schedule.Read') ? (['classTypes'] as const) : []),
    ...(canManagePromos ? (['promos'] as const) : []),
  ] as const;
  const tab = tabs.find((key) => key === requested) ?? 'offers';
  const gymId = access.gym?.gymId ?? '';
  const canRead = access.can('Catalog.Read');
  const canManage = access.can('Catalog.Manage');

  return (
    <div className="mx-auto max-w-5xl space-y-6">
      <div className="space-y-1">
        <h1 className="font-heading text-2xl font-bold">{t('catalog.title')}</h1>
        <p className="text-muted-foreground">{t('catalog.hint')}</p>
      </div>
      {!access.isPending && !access.gym && <p className="text-muted-foreground">{t('settings.noGym')}</p>}
      {access.gym && !access.isPending && !canRead && <p className="text-muted-foreground">{t('settings.notAllowed')}</p>}
      {canRead && (
        <>
          <div role="tablist" aria-label={t('catalog.title')} className="flex gap-1 border-b">
            {tabs.map((key) => (
              <button
                key={key}
                role="tab"
                type="button"
                aria-selected={tab === key}
                onClick={() => setParams(key === 'offers' ? {} : { tab: key }, { replace: true })}
                className={cn(
                  '-mb-px border-b-2 px-3 py-2 text-sm font-medium outline-none focus-visible:ring-2 focus-visible:ring-ring',
                  tab === key ? 'border-primary text-foreground' : 'border-transparent text-muted-foreground hover:text-foreground',
                )}
              >
                {t(`catalog.tabs.${key}`)}
              </button>
            ))}
          </div>
          <div role="tabpanel">
            {tab === 'offers' && <OffersPanel gymId={gymId} canManage={canManage} />}
            {tab === 'services' && <ServicesPanel gymId={gymId} canManage={canManage} />}
            {tab === 'classTypes' && <ClassTypesPanel gymId={gymId} canManage={access.can('Schedule.Manage')} />}
            {tab === 'promos' && <PromoCodesPanel gymId={gymId} />}
          </div>
        </>
      )}
    </div>
  );
}
