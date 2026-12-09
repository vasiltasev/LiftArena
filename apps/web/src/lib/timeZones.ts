/** IANA zones the browser knows, North Macedonia's first (most gyms), then the rest alphabetically. */
export function timeZones(): string[] {
  const all = typeof Intl.supportedValuesOf === 'function' ? Intl.supportedValuesOf('timeZone') : [];
  return ['Europe/Skopje', ...all.filter((zone) => zone !== 'Europe/Skopje')];
}
