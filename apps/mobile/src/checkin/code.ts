import { hmac } from '@noble/hashes/hmac.js';
import { sha256 } from '@noble/hashes/sha2.js';

/**
 * Rotating QR codes on the phone (#40, ADR 0006): the same rules as the API's `QrCodes` class.
 * code = "version.gymUserId.window.E.signature" (T for the staff time clock), window = Unix seconds / 30,
 * signature = first 16 bytes of HMAC-SHA256(secret, "gymUserId.window.E"), base64url; gymUserId without dashes.
 * Works offline: the secret came from the API once and lives in SecureStore. Both sides test the same vector.
 */
export const windowSeconds = 30;

const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_';

export function fromBase64Url(text: string): Uint8Array {
  const bytes: number[] = [];
  let buffer = 0;
  let bits = 0;
  for (const char of text) {
    const value = alphabet.indexOf(char);
    if (value < 0) throw new Error('Not base64url');
    buffer = (buffer << 6) | value;
    bits += 6;
    if (bits >= 8) {
      bits -= 8;
      bytes.push((buffer >> bits) & 0xff);
    }
  }
  return Uint8Array.from(bytes);
}

export function toBase64Url(bytes: Uint8Array): string {
  let text = '';
  let buffer = 0;
  let bits = 0;
  for (const byte of bytes) {
    buffer = (buffer << 8) | byte;
    bits += 8;
    while (bits >= 6) {
      bits -= 6;
      text += alphabet[(buffer >> bits) & 0x3f];
    }
    buffer &= (1 << bits) - 1; // keep only the bits not written yet
  }
  if (bits > 0) text += alphabet[(buffer << (6 - bits)) & 0x3f];
  return text;
}

export function windowAt(epochMs: number): number {
  return Math.floor(epochMs / 1000 / windowSeconds);
}

/** Seconds until the next code. */
export function secondsLeft(epochMs: number): number {
  return windowSeconds - (Math.floor(epochMs / 1000) % windowSeconds);
}

/** "E" lets someone in (the Check-in tab); "T" clocks a staff member in or out (#131). The signature covers it. */
export type CodePurpose = 'E' | 'T';

export function entryCode(secret: Uint8Array, version: number, gymUserId: string, window: number, purpose: CodePurpose = 'E'): string {
  const id = gymUserId.replaceAll('-', '').toLowerCase();
  const message = new TextEncoder().encode(`${id}.${window}.${purpose}`);
  const signature = toBase64Url(hmac(sha256, secret, message).slice(0, 16));
  return `${version}.${id}.${window}.${purpose}.${signature}`;
}
