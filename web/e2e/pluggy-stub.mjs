/**
 * Pluggy's API as the E2E run sees it (030), and Binance's (034): one invented bank with an account and a card.
 * Started by playwright.config.ts; scripts/verify-e2e.sh points the API at it, with
 * made-up credentials, so a run never reaches the owner's bank.
 */
import { createServer } from 'node:http';
import process from 'node:process';
import { URL } from 'node:url';

const PORT = Number(process.env.PLUGGY_STUB_PORT ?? 5179);

const accounts = [
  { id: 'e2e-conta', type: 'BANK', name: 'Conta Azul', number: '0001/12345-6', currencyCode: 'BRL', balance: 2000 },
  { id: 'e2e-cartao', type: 'CREDIT', name: 'Cartão Azul', number: '7788', currencyCode: 'BRL', balance: 180.5 },
];

const row = (id, date, description, amount, category, status = 'POSTED', creditCardMetadata = undefined) => ({
  id, date, description, amount, category, status, creditCardMetadata, currencyCode: 'BRL',
});

const rows = {
  'e2e-conta': [
    row('c1', '2026-03-10T15:00:00.000Z', 'Pix recebido Ada', 500, 'Transfer - PIX'),
    row('c2', '2026-03-11T01:30:00.000Z', 'Pagamento de fatura', -120, 'Credit card payment'),
    row('c3', '2026-03-12T15:00:00.000Z', 'Padaria Central', -12.5, 'Groceries'),
    row('c4', '2026-03-12T15:00:00.000Z', 'Padaria Central', -12.5, 'Groceries'),
    row('c5', '2026-03-13T15:00:00.000Z', 'Mercado', -30, 'Groceries', 'PENDING'),
  ],
  // The payment settles a bill from before the history; the last row falls on a later bill (031).
  'e2e-cartao': [
    row('k0', '2026-03-01T15:00:00.000Z', 'Pagamento recebido', -500, 'Credit card payment'),
    row('k1', '2026-03-12T15:00:00.000Z', 'Farmácia', 80.5, 'Pharmacy', 'PENDING'),
    row('k2', '2026-03-12T15:00:00.000Z', 'Loja de Móveis', 100, 'Shopping', 'PENDING', { installmentNumber: 2, totalInstallments: 2 }),
  ],
};

const investments = [
  {
    id: 'i1', type: 'FIXED_INCOME', subtype: 'CDB', name: 'CDB - BANCO AZUL S.A.', currencyCode: 'BRL', balance: 1050.25,
    amountOriginal: 1000, rate: 120, rateType: 'CDI', purchaseDate: '2026-03-02T03:00:00.000Z', dueDate: '2028-03-02T03:00:00.000Z',
  },
];

/** The same process answers as Binance (034): one invented coin, bought twice. */
const fill = (id, orderId, date) => ({
  id, orderId, qty: '15.00000000', quoteQty: '120.00', commission: '0.01500000', commissionAsset: 'E2ECOIN',
  time: Date.parse(date), isBuyer: true,
});

const binance = {
  '/api/v3/time': () => ({ serverTime: Date.now() }),
  '/api/v3/ticker/price': () => [{ symbol: 'E2ECOINBRL', price: '10.00' }],
  '/api/v3/account': () => ({ balances: [{ asset: 'E2ECOIN', free: '29.97000000', locked: '0.00000000' }] }),
  '/api/v3/myTrades': () => [fill(1, 1, '2026-03-10T15:00:00.000Z'), fill(2, 2, '2026-03-12T15:00:00.000Z')],
  '/sapi/v1/account/apiRestrictions': () => ({ enableReading: true }),
};

/** Two rows a page, so a sync has to follow the cursor. */
function page(accountId, after) {
  const all = rows[accountId] ?? [];
  const end = after + 2;
  return { results: all.slice(after, end), next: end < all.length ? `?accountId=${accountId}&after=${end}` : null };
}

function answer(url) {
  if (binance[url.pathname]) {
    return binance[url.pathname]();
  }

  const [, first, second] = url.pathname.split('/');

  switch (first) {
    case 'health':
      return {};
    case 'auth':
      return { apiKey: 'stub' };
    case 'items':
      return { id: second, lastUpdatedAt: '2026-03-13T12:00:00.000Z' };
    case 'accounts':
      return second
        ? accounts.find((account) => account.id === second)
        : { results: url.searchParams.get('itemId') === 'e2e-item' ? accounts : [] };
    case 'investments':
      return { results: url.searchParams.get('itemId') === 'e2e-item' ? investments : [], totalPages: 1 };
    case 'v2':
      return page(url.searchParams.get('accountId'), Number(url.searchParams.get('after') ?? 0));
    default:
      return undefined;
  }
}

createServer((request, response) => {
  const body = answer(new URL(request.url ?? '/', `http://127.0.0.1:${PORT}`));
  request.resume();
  response.writeHead(body ? 200 : 404, { 'Content-Type': 'application/json' });
  response.end(JSON.stringify(body ?? {}));
}).listen(PORT, '127.0.0.1');
