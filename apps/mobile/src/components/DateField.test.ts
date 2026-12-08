import { fromIsoDate, maskDate, toIsoDate } from './DateField';

describe('date of birth typing', () => {
  it('adds the dots while typing', () => {
    expect(maskDate('2')).toBe('2');
    expect(maskDate('2104')).toBe('21.04');
    expect(maskDate('21041998')).toBe('21.04.1998');
    expect(maskDate('21.04.19985')).toBe('21.04.1998');
  });

  it('converts between DD.MM.YYYY and the API date', () => {
    expect(toIsoDate('21.04.1998')).toBe('1998-04-21');
    expect(toIsoDate('')).toBe('');
    expect(toIsoDate('21.04')).toBe('21.04'); // incomplete: left as typed so the schema rejects it
    expect(fromIsoDate('1998-04-21')).toBe('21.04.1998');
  });
});
