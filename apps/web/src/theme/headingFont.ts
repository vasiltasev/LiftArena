/**
 * Loads a gym's heading font (DESIGN.md presets, all with Cyrillic) from Google Fonts the first time it's needed.
 * Inter is already in index.html. Only the two heading weights are fetched, and each font only once per page.
 */
const loaded = new Set<string>(['Inter']);

export function ensureHeadingFont(font: string | undefined): void {
  if (!font || loaded.has(font) || typeof document === 'undefined') {
    return;
  }
  loaded.add(font);
  const link = document.createElement('link');
  link.rel = 'stylesheet';
  link.href = `https://fonts.googleapis.com/css2?family=${encodeURIComponent(font).replace(/%20/g, '+')}:wght@600;700&display=swap&subset=cyrillic,latin`;
  link.dataset.headingFont = font;
  document.head.append(link);
}
