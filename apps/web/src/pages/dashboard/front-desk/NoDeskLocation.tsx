import { MapPin } from 'lucide-react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router';
import { useGymAccess } from '@/gym/useGymAccess';

/**
 * Why the desk can't check people in (#119). A gym without any open location needs one first: whoever can add
 * locations gets a link to Settings → Locations, everyone else is told to ask the owner. When the gym has locations
 * but none of them is this person's, only the owner can fix it, so they're told to ask.
 */
export function NoDeskLocation({ gymHasOpenLocation }: { gymHasOpenLocation: boolean }) {
  const { t } = useTranslation();
  const access = useGymAccess();

  if (gymHasOpenLocation) {
    return <p className="text-muted-foreground">{t('checkin.noLocation')}</p>;
  }

  if (!access.can('Locations.Manage')) {
    return <p className="text-muted-foreground">{t('checkin.noOpenLocationAsk')}</p>;
  }

  return (
    <p className="flex flex-wrap items-center gap-1 text-muted-foreground">
      <MapPin aria-hidden className="size-4" />
      {t('checkin.noOpenLocation')}
      <Link to="/dashboard/settings/locations" className="font-medium text-foreground underline underline-offset-4">
        {t('checkin.addLocation')}
      </Link>
    </p>
  );
}
