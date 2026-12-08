import { useEffect } from 'react';
import { useGetBranding } from '@liftarena/shared/api';
import { useTheme } from '@/theme/ThemeProvider';

/**
 * The dashboard wears the current gym's brand (white-label): its colors and heading font replace LiftArena's neutral
 * indigo while the gym is open, and the neutral brand comes back when leaving the dashboard.
 */
export function useGymBranding(gymId: string | undefined): void {
  const { setBranding } = useTheme();
  const branding = useGetBranding(gymId ?? '', { query: { enabled: Boolean(gymId) } });
  const data = branding.data;

  useEffect(() => {
    if (data) {
      setBranding({ primaryColor: data.primaryColor, secondaryColor: data.secondaryColor, accentColor: data.accentColor, fontFamily: data.fontFamily });
    }
  }, [data, setBranding]);

  useEffect(() => () => setBranding(null), [setBranding]);
}
