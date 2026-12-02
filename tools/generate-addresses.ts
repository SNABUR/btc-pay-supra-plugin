#!/usr/bin/env node
// Generates SUPRA L1 addresses (public only) from a BIP-39 mnemonic.
//
// Derivation (SLIP-0010 ed25519, hardened only): m/44'/637'/{index}'/0'/0'
// Address: 0x + hex(sha3_256(pubkey_ed25519 || 0x00)) -- the single-key scheme byte.
// Matches SupraAccount.fromDerivePath in supra-l1-sdk.
//
// The file is plain JavaScript so `node generate-addresses.ts` works without a
// TypeScript runtime; `npx tsx generate-addresses.ts` works too.
const { validateMnemonic, mnemonicToSeedSync } = require('@scure/bip39');
const { wordlist } = require('@scure/bip39/wordlists/english.js');
const { ed25519 } = require('@noble/curves/ed25519.js');
const { sha3_256 } = require('@noble/hashes/sha3.js');
const { hmac } = require('@noble/hashes/hmac.js');
const { sha512 } = require('@noble/hashes/sha2.js');
const { bytesToHex } = require('@noble/hashes/utils.js');

const HARDENED = 0x80000000;
const ED25519_SEED = new TextEncoder().encode('ed25519 seed');

// Standard all-zero-entropy BIP-39 test vector (24 words).
const SELFTEST_MNEMONIC =
  'abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon ' +
  'abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon art';
// Index 0 of the mnemonic above, produced with supra-l1-sdk 5.0.2:
// SupraAccount.fromDerivePath("m/44'/637'/0'/0'/0'", SELFTEST_MNEMONIC).address()
const SELFTEST_ADDRESS = '0x226b5b5c15d19946b1fd26c3e4ad36833fd8c9c11c612b1327e608f824a5f2d4';

function masterNode(seed) {
  const i = hmac(sha512, ED25519_SEED, seed);
  return { key: i.slice(0, 32), chainCode: i.slice(32) };
}

function childNode(parent, index) {
  if (index < HARDENED) throw new Error('SLIP-0010 ed25519 only supports hardened derivation');
  const data = new Uint8Array(37);
  data[0] = 0x00;
  data.set(parent.key, 1);
  new DataView(data.buffer).setUint32(33, index, false);
  const i = hmac(sha512, parent.chainCode, data);
  return { key: i.slice(0, 32), chainCode: i.slice(32) };
}

function deriveAddress(seed, index) {
  let node = masterNode(seed);
  for (const segment of [44, 637, index, 0, 0]) node = childNode(node, HARDENED + segment);

  const publicKey = ed25519.getPublicKey(node.key);
  const authKey = new Uint8Array(publicKey.length + 1);
  authKey.set(publicKey);
  authKey[publicKey.length] = 0x00;
  return '0x' + bytesToHex(sha3_256(authKey));
}

function fail(message) {
  console.error(message);
  process.exit(1);
}

function usage() {
  console.error('Usage:');
  console.error('  MNEMONIC="..." node generate-addresses.ts [--start 0] [--count 100]');
  console.error('  node generate-addresses.ts --mnemonic "<24 words>" [--start 0] [--count 100]');
  console.error('  node generate-addresses.ts --selftest');
  console.error('');
  console.error('Prefer the MNEMONIC env var: --mnemonic puts the seed in the shell history and in ps.');
}

function parseStart(raw) {
  const start = Number(raw);
  if (!Number.isInteger(start) || start < 0 || start > HARDENED) fail('--start must be an index between 0 and 2147483648');
  return start;
}

function parseCount(raw) {
  const count = Number(raw);
  if (!Number.isInteger(count) || count < 1) fail('--count must be a positive integer');
  // The largest valid index is 0x7fffffff; a larger count would overflow HARDENED + index.
  if (count > HARDENED) fail('--count must be at most 2147483648 (0x80000000)');
  return count;
}

function selftest() {
  const address = deriveAddress(mnemonicToSeedSync(SELFTEST_MNEMONIC), 0);
  if (address !== SELFTEST_ADDRESS) {
    fail(`Selftest failed: expected ${SELFTEST_ADDRESS}, got ${address}`);
  }
  console.log('OK');
}

function main(argv) {
  if (argv.includes('--selftest')) return selftest();

  let mnemonic = process.env.MNEMONIC;
  let count = 1;
  let start = 0;
  for (let i = 0; i < argv.length; i++) {
    if (argv[i] === '--mnemonic') mnemonic = argv[++i];
    else if (argv[i] === '--count') count = parseCount(argv[++i]);
    else if (argv[i] === '--start') start = parseStart(argv[++i]);
    else if (argv[i] === '--help' || argv[i] === '-h') return usage();
    // Never echo the raw token: a bare seed phrase must not reach logs or terminals.
    else fail('Unknown argument (run with --help for usage).');
  }

  if (!mnemonic) {
    usage();
    process.exit(1);
  }
  if (!validateMnemonic(mnemonic, wordlist)) fail('Invalid BIP-39 mnemonic (English wordlist)');

  const seed = mnemonicToSeedSync(mnemonic);
  for (let index = start; index < start + count; index++) console.log(deriveAddress(seed, index));
}

try {
  main(process.argv.slice(2));
} catch (error) {
  fail(error instanceof Error ? error.message : String(error));
}
