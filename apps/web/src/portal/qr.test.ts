import { describe, expect, it } from 'vitest';
import { fromBase64Url } from '@liftarena/shared/checkin';
import { entryCode } from './qr';

describe('web QR codes', () => {
  it('match the API and the phone for the shared test vector (apps/api/tests/LiftArena.CheckIn.Tests/QrCodesTests.cs)', async () => {
    const secret = fromBase64Url('fBuSB6tP0Fl3EqGpVstRTu4c0wirJGFE2lwxJoZqz-Q');
    expect(await entryCode(secret, 1, '0193a5b2-7c41-7d2e-9f10-123456789abc', 59_366_400)).toBe('1.0193a5b27c417d2e9f10123456789abc.59366400.E.8AAcAr3DTmLDY9u5zu_Lkw');
    expect(await entryCode(secret, 1, '0193a5b2-7c41-7d2e-9f10-123456789abc', 59_366_400, 'T')).toBe('1.0193a5b27c417d2e9f10123456789abc.59366400.T.beyin7uYMXGINOElGaQxVA');
  });
});
