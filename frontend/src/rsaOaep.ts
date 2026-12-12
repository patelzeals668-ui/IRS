import { sha256 } from '@noble/hashes/sha2.js'

// RSA-OAEP (SHA-256, MGF1-SHA-256, empty label) per RFC 8017 section 7.1.1.
// Used only when Web Crypto is unavailable (plain-HTTP origins), so the password is still never sent in plaintext.

const HASH_LEN = 32

function fromBase64(value: string): Uint8Array {
  return Uint8Array.from(atob(value), (c) => c.charCodeAt(0))
}

function toBigInt(bytes: Uint8Array): bigint {
  let hex = ''
  bytes.forEach((b) => (hex += b.toString(16).padStart(2, '0')))
  return BigInt('0x' + (hex || '0'))
}

function toBytes(value: bigint, length: number): Uint8Array {
  const hex = value.toString(16).padStart(length * 2, '0')
  const out = new Uint8Array(length)
  for (let i = 0; i < length; i++) out[i] = parseInt(hex.substring(i * 2, i * 2 + 2), 16)
  return out
}

function modPow(base: bigint, exponent: bigint, modulus: bigint): bigint {
  let result = 1n
  base %= modulus
  while (exponent > 0n) {
    if (exponent & 1n) result = (result * base) % modulus
    base = (base * base) % modulus
    exponent >>= 1n
  }
  return result
}

function mgf1(seed: Uint8Array, length: number): Uint8Array {
  const out = new Uint8Array(length)
  const input = new Uint8Array(seed.length + 4)
  input.set(seed)
  for (let counter = 0, offset = 0; offset < length; counter++, offset += HASH_LEN) {
    new DataView(input.buffer).setUint32(seed.length, counter)
    out.set(sha256(input).subarray(0, Math.min(HASH_LEN, length - offset)), offset)
  }
  return out
}

/** Encrypts <paramref name="message"/> for the RSA public key given as base64 big-endian modulus and exponent. */
export function rsaOaepEncrypt(modulusB64: string, exponentB64: string, message: Uint8Array): Uint8Array {
  const modulusBytes = fromBase64(modulusB64)
  const n = toBigInt(modulusBytes)
  const e = toBigInt(fromBase64(exponentB64))
  const k = (n.toString(16).length + 1) >> 1
  if (k < 2 * HASH_LEN + 2 || message.length > k - 2 * HASH_LEN - 2) throw new Error('Message too long for RSA-OAEP.')

  const db = new Uint8Array(k - HASH_LEN - 1)
  db.set(sha256(new Uint8Array(0)))
  db[db.length - message.length - 1] = 0x01
  db.set(message, db.length - message.length)

  const seed = crypto.getRandomValues(new Uint8Array(HASH_LEN))
  const dbMask = mgf1(seed, db.length)
  for (let i = 0; i < db.length; i++) db[i] ^= dbMask[i]
  const seedMask = mgf1(db, HASH_LEN)
  for (let i = 0; i < HASH_LEN; i++) seed[i] ^= seedMask[i]

  const em = new Uint8Array(k)
  em.set(seed, 1)
  em.set(db, 1 + HASH_LEN)
  return toBytes(modPow(toBigInt(em), e, n), k)
}
