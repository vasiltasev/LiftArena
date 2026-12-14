import { entryCode, fromBase64Url, secondsLeft, toBase64Url, windowAt } from './code';

describe('QR codes on the phone', () => {
  it('matches the API for the shared test vector (apps/api/tests/LiftArena.CheckIn.Tests/QrCodesTests.cs)', () => {
    const secret = fromBase64Url('fBuSB6tP0Fl3EqGpVstRTu4c0wirJGFE2lwxJoZqz-Q');
    expect(toBase64Url(secret)).toBe('fBuSB6tP0Fl3EqGpVstRTu4c0wirJGFE2lwxJoZqz-Q');
    expect(entryCode(secret, 1, '0193a5b2-7c41-7d2e-9f10-123456789abc', 59_366_400)).toBe(
      '1.0193a5b27c417d2e9f10123456789abc.59366400.E.8AAcAr3DTmLDY9u5zu_Lkw',
    );
    expect(entryCode(secret, 1, '0193a5b2-7c41-7d2e-9f10-123456789abc', 59_366_400, 'T')).toBe(
      '1.0193a5b27c417d2e9f10123456789abc.59366400.T.beyin7uYMXGINOElGaQxVA',
    );
  });

  it('changes every 30 seconds and counts down to the change', () => {
    const at = Date.UTC(2026, 11, 9, 18, 0, 15);
    expect(windowAt(at)).toBe(windowAt(at + 14_000));
    expect(windowAt(at + 15_000)).toBe(windowAt(at) + 1);
    expect(secondsLeft(at)).toBe(15);
  });

  it('round-trips base64url of every length', () => {
    for (let length = 0; length < 20; length++) {
      const bytes = Uint8Array.from({ length }, (_, i) => (i * 37 + length) & 0xff);
      expect(fromBase64Url(toBase64Url(bytes))).toEqual(bytes);
    }
  });
});
