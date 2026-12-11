import { IBMPlexSans_700Bold } from '@expo-google-fonts/ibm-plex-sans/700Bold';
import { Inter_700Bold } from '@expo-google-fonts/inter/700Bold';
import { Manrope_700Bold } from '@expo-google-fonts/manrope/700Bold';
import { Montserrat_700Bold } from '@expo-google-fonts/montserrat/700Bold';
import { NunitoSans_700Bold } from '@expo-google-fonts/nunito-sans/700Bold';
import { OpenSans_700Bold } from '@expo-google-fonts/open-sans/700Bold';
import { Roboto_700Bold } from '@expo-google-fonts/roboto/700Bold';
import { Rubik_700Bold } from '@expo-google-fonts/rubik/700Bold';
import { isLoaded, loadAsync } from 'expo-font';
import type { HeadingFont } from '@liftarena/shared/theme';

/**
 * The gym's heading font (#23, DESIGN.md: the brand font only for headings, body text always Inter). Only the Bold
 * weight of each preset is in the app (imported from its 700Bold folder, so no other weight is bundled), and only the
 * selected gym's font is loaded, the first time it's needed. Every preset supports Cyrillic.
 */
const fonts: Record<HeadingFont, { name: string; source: number }> = {
  Inter: { name: 'Inter_700Bold', source: Inter_700Bold as number },
  Manrope: { name: 'Manrope_700Bold', source: Manrope_700Bold as number },
  Montserrat: { name: 'Montserrat_700Bold', source: Montserrat_700Bold as number },
  Roboto: { name: 'Roboto_700Bold', source: Roboto_700Bold as number },
  Rubik: { name: 'Rubik_700Bold', source: Rubik_700Bold as number },
  'Nunito Sans': { name: 'NunitoSans_700Bold', source: NunitoSans_700Bold as number },
  'IBM Plex Sans': { name: 'IBMPlexSans_700Bold', source: IBMPlexSans_700Bold as number },
  'Open Sans': { name: 'OpenSans_700Bold', source: OpenSans_700Bold as number },
};

export const defaultHeadingFont = fonts.Inter.name;

/** The font name to use in styles for a gym's choice: unknown names (or none) fall back to Inter. */
export function headingFontName(family: string | undefined): string {
  return (family && family in fonts ? fonts[family as HeadingFont] : fonts.Inter).name;
}

/** Loads the gym's heading font if it isn't yet; resolves with the name to use (Inter if loading fails). */
export async function loadHeadingFont(family: string | undefined): Promise<string> {
  const font = family && family in fonts ? fonts[family as HeadingFont] : fonts.Inter;
  if (isLoaded(font.name)) {
    return font.name;
  }

  try {
    await loadAsync({ [font.name]: font.source });
    return font.name;
  } catch {
    return defaultHeadingFont;
  }
}
