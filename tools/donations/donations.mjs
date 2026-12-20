// Adds up SanLauncher's donations into one public file the launcher reads (Support page: goal bar + supporters).
// Runs on GitHub Actions (.github/workflows/donations.yml): the LivePix keys stay in the repo's secrets and never
// reach the launcher. Node 20+, no packages.
//
//   node donations.mjs <previous.json|-> <out.json>
//
// Env: LIVEPIX_CLIENT_ID, LIVEPIX_CLIENT_SECRET (LivePix dashboard → Settings → API, scopes messages:read and
// payments:read), DONATION_GOAL (BRL, default 5000), SOLANA_ADDRESS (the USDT-on-Solana address shown in the
// launcher; optional).
//
// What is published: the total, the goal, how many people gave, and the latest supporters with the name and message
// they typed on LivePix and a tier (bronze/silver/gold) from what that name gave in all. Never an amount per person.
import { readFileSync, writeFileSync } from 'node:fs';

const [prevPath, outPath] = process.argv.slice(2);
const GOAL = Number(process.env.DONATION_GOAL || 5000);
const SOL = (process.env.SOLANA_ADDRESS || '').trim();
const USDT_MINT = 'Es9vMFrzaCERmJfrF4H2FYD4KCoNkY11McCe8BenwNYB';
const RECENT = 30;
const tier = (brl) => (brl >= 200 ? 'gold' : brl >= 50 ? 'silver' : 'bronze');
// "anônimo", "anonimo", "anon", empty: the person did not want a name shown.
const anonymous = (name) => !name || /^\s*an[oô]n(imo|ima|ymous)?\s*$/i.test(name);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

let prev = {};
try { if (prevPath && prevPath !== '-') prev = JSON.parse(readFileSync(prevPath, 'utf8')); } catch { prev = {}; }

async function json(url, init) {
  const r = await fetch(url, init);
  if (!r.ok) throw new Error(`${init?.method || 'GET'} ${url.split('?')[0]}: ${r.status} ${(await r.text()).slice(0, 200)}`);
  return r.json();
}

// ---- LivePix: every payment counts for the total; messages carry the name and the text ----
async function livepix() {
  const id = process.env.LIVEPIX_CLIENT_ID, secret = process.env.LIVEPIX_CLIENT_SECRET;
  if (!id || !secret) throw new Error('LIVEPIX_CLIENT_ID / LIVEPIX_CLIENT_SECRET are not set');
  const tok = await json('https://oauth.livepix.gg/oauth2/token', {
    method: 'POST',
    headers: { 'content-type': 'application/x-www-form-urlencoded' },
    body: new URLSearchParams({ grant_type: 'client_credentials', client_id: id, client_secret: secret, scope: 'messages:read payments:read' }),
  });
  const auth = { headers: { authorization: `Bearer ${tok.access_token}` } };
  // No currency filter in the request (with ?currency=BRL the API answered with nothing); keep BRL here instead.
  const all = async (path) => {
    const out = [];
    for (let page = 1; page <= 200; page++) {
      const { data = [] } = await json(`https://api.livepix.gg/v2/${path}?limit=100&page=${page}`, auth);
      out.push(...data);
      if (data.length < 100) break;
    }
    const brl = out.filter((x) => !x.currency || String(x.currency).toUpperCase() === 'BRL');
    console.log(`livepix ${path}: ${out.length} found, ${brl.length} in BRL`);
    return brl;
  };
  const [payments, messages] = [await all('payments'), await all('messages')];
  if (!payments.length) {
    // Nothing at all: say which account the keys belong to (yes/no only) and whether the wallet saw money.
    try {
      const a = await json('https://api.livepix.gg/v2/account', auth);
      console.log(`livepix account is the launcher's (sanchesss): ${String(a.data?.username).toLowerCase() === 'sanchesss' ? 'yes' : 'no'}`);
    } catch (e) { console.log('livepix account: ' + e.message.split(':').pop().trim().slice(0, 80)); }
    try {
      const w = await json('https://api.livepix.gg/v2/wallet/BRL/transactions?limit=100', auth);
      console.log(`livepix wallet: ${(w.data || []).filter((t) => t.amount > 0).length} incoming`);
    } catch (e) { console.log('livepix wallet: ' + e.message.split(':').pop().trim().slice(0, 80)); }
  }
  return { payments, messages };
}

// ---- USDT on Solana: incoming transfers to the address's USDT accounts, priced in BRL once, when first seen ----
async function solana(known) {
  if (!SOL) return [];
  const rpc = async (method, params) => {
    for (let i = 0; i < 5; i++) {
      const r = await fetch('https://api.mainnet-beta.solana.com', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ jsonrpc: '2.0', id: 1, method, params }) });
      if (r.status === 429) { await sleep(2000 * (i + 1)); continue; }
      const j = await r.json();
      if (j.error) throw new Error(`solana ${method}: ${j.error.message}`);
      return j.result;
    }
    throw new Error(`solana ${method}: rate limited`);
  };
  const accounts = (await rpc('getTokenAccountsByOwner', [SOL, { mint: USDT_MINT }, { encoding: 'jsonParsed' }])).value.map((a) => a.pubkey);
  const seen = new Map(known.map((c) => [c.sig, c]));
  let rate = null;
  const out = [...known];
  for (const acct of accounts) {
    let before;
    for (;;) {
      const sigs = await rpc('getSignaturesForAddress', [acct, { limit: 1000, ...(before ? { before } : {}) }]);
      for (const s of sigs) {
        if (s.err || seen.has(s.signature)) continue;
        const tx = await rpc('getTransaction', [s.signature, { encoding: 'jsonParsed', maxSupportedTransactionVersion: 0 }]);
        await sleep(250);
        if (!tx) continue;
        const keys = tx.transaction.message.accountKeys.map((k) => k.pubkey ?? k);
        const at = keys.indexOf(acct);
        const bal = (list) => Number((list || []).find((b) => b.accountIndex === at && b.mint === USDT_MINT)?.uiTokenAmount?.uiAmountString ?? 0);
        const usd = bal(tx.meta.postTokenBalances) - bal(tx.meta.preTokenBalances);
        seen.set(s.signature, true);
        if (usd < 0.5) continue; // outgoing, or dust
        if (rate == null) {
          const q = await json('https://economia.awesomeapi.com.br/json/last/USD-BRL');
          rate = Number(q.USDBRL.bid);
        }
        out.push({ sig: s.signature, usd: Math.round(usd * 100) / 100, brl: Math.round(usd * rate * 100) / 100, at: new Date((s.blockTime || tx.blockTime) * 1000).toISOString() });
      }
      if (sigs.length < 1000) break;
      before = sigs[sigs.length - 1].signature;
    }
  }
  return out;
}

const { payments, messages } = await livepix();
let crypto = Array.isArray(prev.crypto) ? prev.crypto : [];
try { crypto = await solana(crypto); } catch (e) { console.error('crypto skipped this run:', e.message); }

const cents = (n) => Math.round(Number(n) || 0);
const byRef = new Map(messages.map((m) => [m.reference, m]));
// Per name: what it gave in all, for its tier. Message-less payments and crypto are anonymous, one supporter each.
const given = new Map();
const entries = [];
for (const p of payments) {
  const m = byRef.get(p.reference);
  const name = m && !anonymous(m.username) ? m.username.trim().slice(0, 32) : null;
  const brl = cents(p.amount) / 100;
  if (name) given.set(name.toLowerCase(), (given.get(name.toLowerCase()) || 0) + brl);
  entries.push({ name, msg: m && !m.flagged ? (m.message || '').trim().slice(0, 60) : '', at: p.createdAt, brl, via: 'pix' });
}
for (const c of crypto) entries.push({ name: null, msg: '', at: c.at, brl: c.brl, via: 'crypto' });
entries.sort((a, b) => (a.at < b.at ? 1 : -1));

const total = Math.round(entries.reduce((s, e) => s + e.brl, 0) * 100) / 100;
const supporters = given.size + entries.filter((e) => !e.name).length;
const recent = [];
const shown = new Set();
for (const e of entries) {
  // One row per named supporter (their latest message); anonymous gifts each get a row.
  if (e.name && shown.has(e.name.toLowerCase())) continue;
  if (e.name) shown.add(e.name.toLowerCase());
  recent.push({ name: e.name, msg: e.msg, at: e.at, via: e.via, tier: tier(e.name ? given.get(e.name.toLowerCase()) : e.brl) });
  if (recent.length >= RECENT) break;
}

const data = { goal: GOAL, currency: 'BRL', total, supporters, recent, crypto, updated: new Date().toISOString() };
// Same numbers as last time: keep the old file (and its date), so the workflow has nothing to commit.
const same = JSON.stringify({ ...prev, updated: 0 }) === JSON.stringify({ ...data, updated: 0 });
writeFileSync(outPath, JSON.stringify(same ? prev : data, null, 1) + '\n');
console.log(same ? 'no change' : `total R$ ${total} of ${GOAL}, ${supporters} supporters`);
