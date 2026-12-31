// Opens pack.bin with a code. The code is checked on this device and never sent anywhere.
const ROOT = new URL('..', import.meta.url).pathname, NAME = 'sh';
const SALT = new TextEncoder().encode('SleekHub dev pack 1'), ROUNDS = 600000;
const text = bytes => btoa(String.fromCharCode(...new Uint8Array(bytes))).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
const bytes = s => Uint8Array.from(atob(s.replace(/-/g, '+').replace(/_/g, '/')), c => c.charCodeAt(0));

/** The key for a code, as text. */
export async function keyOf(code) {
  const from = await crypto.subtle.importKey('raw', new TextEncoder().encode(code), 'PBKDF2', false, ['deriveBits']);
  return text(await crypto.subtle.deriveBits({ name: 'PBKDF2', hash: 'SHA-256', salt: SALT, iterations: ROUNDS }, from, 256));
}

/** What is in the pack, or null when the key is not the right one. */
export async function open(key) {
  let k;
  try { k = await crypto.subtle.importKey('raw', bytes(key), 'AES-GCM', false, ['decrypt']); } catch { return null; }
  const r = await fetch(new URL('pack.bin', import.meta.url), { cache: 'no-cache' });
  if (!r.ok) throw new Error('unreachable');
  const all = new Uint8Array(await r.arrayBuffer());
  let packed;
  try { packed = await crypto.subtle.decrypt({ name: 'AES-GCM', iv: all.subarray(0, 12) }, k, all.subarray(12)); } catch { return null; }
  return new Response(new Blob([packed]).stream().pipeThrough(new DecompressionStream('gzip'))).json();
}

/** Keeps the key on this device: in a cookie, which an iPhone copies along to the home screen, and once more beside it. */
export function remember(key) {
  document.cookie = `${NAME}=${key}; Path=${ROOT}; Max-Age=34560000; SameSite=Lax${location.protocol === 'https:' ? '; Secure' : ''}`;
  try { localStorage.setItem(NAME, key); } catch { /* the cookie is enough */ }
}
/** Keys this device may know, best first. */
export function known() {
  let kept = null;
  try { kept = localStorage.getItem(NAME); } catch { /* not allowed */ }
  return [...new Set([document.cookie.split('; ').find(c => c.startsWith(NAME + '='))?.slice(NAME.length + 1), location.hash.slice(1), kept])].filter(k => /^[\w-]{43}$/.test(k ?? ''));
}
export function forget() {
  document.cookie = `${NAME}=; Path=${ROOT}; Max-Age=0`;
  try { localStorage.removeItem(NAME); } catch { /* not allowed */ }
}
