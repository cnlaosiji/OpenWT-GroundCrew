// Run before compilation when a trust anchor is explicitly selected.
const crypto = require('node:crypto'),
  fs = require('node:fs'),
  path = require('node:path');
const { GC_PEM: file, GC_PIN: pin, GC_OUTPUT: out } = process.env;
if (!file || !/^[0-9a-f]{64}$/.test(pin))
  throw Error('Provide both GroundCrewPublicKey and GroundCrewSpkiSha256');
if (fs.statSync(file).size > 4096) throw Error('Oversized public key');
const input = fs.readFileSync(file, 'utf8').trim();
if (!/^-----BEGIN PUBLIC KEY-----\r?\n[A-Za-z0-9+/=\r\n]+\r?\n-----END PUBLIC KEY-----$/.test(input))
  throw Error('Only a single SPKI PUBLIC KEY is accepted');
const pub = crypto.createPublicKey(input);
if (pub.asymmetricKeyType !== 'ec' || pub.asymmetricKeyDetails.namedCurve !== 'prime256v1')
  throw Error('Only P-256 is accepted');
const der = pub.export({ type: 'spki', format: 'der' });
if (crypto.createHash('sha256').update(der).digest('hex') !== pin) throw Error('SPKI fingerprint mismatch');
const pem = pub.export({ type: 'spki', format: 'pem' });
const source =
  'namespace Wop; internal static class ' +
  (process.env.GC_INDEX === '1' ? 'CatalogTrust' : 'PinnedTrust') +
  ' { internal const string Key = ' +
  JSON.stringify(pem) +
  '; }\n';
fs.mkdirSync(path.dirname(out), { recursive: true });
fs.writeFileSync(out, source);
