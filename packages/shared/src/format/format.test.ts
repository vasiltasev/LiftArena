import { describe, expect, it } from 'vitest';
import { formatDate, formatDateTime, formatMoney as formatMoneyRaw, formatTime, toMajorUnits } from './index';

// Intl puts a (narrow) no-break space between number and currency, so the two never end up on separate lines.
// Correct for display; normalized here to plain spaces (the regex's whitespace class matches both kinds) so the
// expectations stay readable.
const whitespace = /\s/g;
const formatMoney = (...args: Parameters<typeof formatMoneyRaw>) => formatMoneyRaw(...args).replace(whitespace, ' ');

describe('formatMoney', () => {
  it('turns MKD minor units into Macedonian and English formats', () => {
    expect(formatMoney({ amount: 199_000, currency: 'MKD' }, 'mk')).toBe('1.990,00 ден.');
    expect(formatMoney({ amount: 199_000, currency: 'MKD' }, 'en')).toBe('MKD 1,990.00');
  });

  it("uses the currency's own number of decimals", () => {
    expect(formatMoney({ amount: 1_250, currency: 'EUR' }, 'en')).toBe('€12.50');
    expect(formatMoney({ amount: 500, currency: 'JPY' }, 'en')).toBe('JP¥500');
  });
});

describe('dates and times', () => {
  it('never shifts a calendar date by a day', () => {
    expect(formatDate('2026-12-07', 'en')).toBe('7 Dec 2026');
  });

  it("shows moments in the location's time zone, across a daylight saving change", () => {
    // 06:00 UTC is 07:00 in Skopje in winter (UTC+1) and 08:00 in summer (UTC+2).
    expect(formatTime('2026-03-28T06:00:00Z', 'en', 'Europe/Skopje')).toBe('07:00');
    expect(formatTime('2026-03-30T06:00:00Z', 'en', 'Europe/Skopje')).toBe('08:00');
    expect(formatDateTime('2026-03-30T06:00:00Z', 'en', 'Europe/Skopje')).toBe('30 Mar 2026, 08:00');
  });

  it("converts minor units by the currency's own decimals, like the API", () => {
    expect(toMajorUnits({ amount: 199000, currency: 'MKD' })).toBe(1990);
    expect(toMajorUnits({ amount: 1990, currency: 'JPY' })).toBe(1990);
    expect(toMajorUnits({ amount: 1990, currency: 'KWD' })).toBe(1.99);
  });
});
