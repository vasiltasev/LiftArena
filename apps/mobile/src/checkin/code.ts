import { hmac } from '@noble/hashes/hmac.js';
import { sha256 } from '@noble/hashes/sha2.js';
import { codeMessage, formatCode, type CodePurpose } from '@liftarena/shared/checkin';

/**
 * Rotating QR codes on the phone (#40, ADR 0006). The format lives in @liftarena/shared/checkin (shared with the web);
 * the phone signs with @noble/hashes, so codes are made offline from the secret kept in SecureStore.
 */
export { fromBase64Url, secondsLeft, toBase64Url, windowAt, windowSeconds, type CodePurpose } from '@liftarena/shared/checkin';

export function entryCode(secret: Uint8Array, version: number, gymUserId: string, window: number, purpose: CodePurpose = 'E'): string {
  return formatCode(version, gymUserId, window, purpose, hmac(sha256, secret, codeMessage(gymUserId, window, purpose)));
}
