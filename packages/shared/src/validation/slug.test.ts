import { describe, expect, it } from 'vitest';
import { slugSchema } from './index';
import { slugFromName } from './slug';

describe('slugFromName', () => {
  it.each([
    ['Iron Peak', 'iron-peak'],
    ['Ајрон Пик', 'ajron-pik'],
    ['Фитнес Ќерка Жар', 'fitnes-kjerka-zhar'],
    ['Џим Ѓорче Петров', 'dzhim-gjorche-petrov'],
    ['Šport Čačak', 'sport-cacak'],
    ['  CrossFit -- 365 !!! ', 'crossfit-365'],
    ['Њу Љубов Ѕвезда', 'nju-ljubov-dzvezda'],
  ])('%s → %s', (name, slug) => {
    expect(slugFromName(name)).toBe(slug);
    expect(slugSchema.safeParse(slug).success).toBe(true);
  });

  it('cuts long names at a whole word within 50 characters', () => {
    const slug = slugFromName('Фитнес центар за сите генерации и сите нивоа на подготвеност');
    expect(slug.length).toBeLessThanOrEqual(50);
    expect(slug).toBe('fitnes-centar-za-site-generacii-i-site-nivoa-na');
    expect(slugSchema.safeParse(slug).success).toBe(true);
  });

  it('gives an empty suggestion for names without letters or digits', () => {
    expect(slugFromName('!!!')).toBe('');
  });
});
