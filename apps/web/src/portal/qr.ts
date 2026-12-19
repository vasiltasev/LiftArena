import { codeMessage, formatCode, type CodePurpose } from '@liftarena/shared/checkin';

/**
 * The member's rotating QR code in the browser (#208): the same format as the phone (@liftarena/shared/checkin),
 * signed with the browser's own HMAC-SHA256 (Web Crypto) instead of a JavaScript library. The secret stays in memory:
 * the web never stores it, so codes need a connection here (the phone keeps it offline).
 */
export async function entryCode(secret: Uint8Array, version: number, gymUserId: string, window: number, purpose: CodePurpose = 'E'): Promise<string> {
  // Web Crypto wants ArrayBuffer-backed views (TypeScript's BufferSource); copy into fresh ones.
  const key = await crypto.subtle.importKey('raw', new Uint8Array(secret), { name: 'HMAC', hash: 'SHA-256' }, false, ['sign']);
  const mac = new Uint8Array(await crypto.subtle.sign('HMAC', key, new Uint8Array(codeMessage(gymUserId, window, purpose))));
  return formatCode(version, gymUserId, window, purpose, mac);
}
