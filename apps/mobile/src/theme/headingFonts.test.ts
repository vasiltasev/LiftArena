import { isLoaded, loadAsync } from 'expo-font';
import { headingFontName, loadHeadingFont } from './headingFonts';

jest.mock('expo-font', () => ({ isLoaded: jest.fn(() => false), loadAsync: jest.fn(() => Promise.resolve()) }));

afterEach(() => jest.clearAllMocks());

describe('heading fonts (#23)', () => {
  it('maps every preset to its bold font and anything else to Inter', () => {
    expect(headingFontName('Montserrat')).toBe('Montserrat_700Bold');
    expect(headingFontName('Nunito Sans')).toBe('NunitoSans_700Bold');
    expect(headingFontName('IBM Plex Sans')).toBe('IBMPlexSans_700Bold');
    expect(headingFontName('Comic Sans')).toBe('Inter_700Bold');
    expect(headingFontName(undefined)).toBe('Inter_700Bold');
  });

  it('loads only the chosen font, once', async () => {
    expect(await loadHeadingFont('Manrope')).toBe('Manrope_700Bold');
    expect(loadAsync).toHaveBeenCalledTimes(1);
    expect(Object.keys(jest.mocked(loadAsync).mock.calls[0]![0] as object)).toEqual(['Manrope_700Bold']);

    jest.mocked(isLoaded).mockReturnValueOnce(true);
    await loadHeadingFont('Manrope');
    expect(loadAsync).toHaveBeenCalledTimes(1);
  });

  it('falls back to Inter when a font can’t be loaded', async () => {
    jest.mocked(loadAsync).mockRejectedValueOnce(new Error('broken file'));
    expect(await loadHeadingFont('Rubik')).toBe('Inter_700Bold');
  });
});
