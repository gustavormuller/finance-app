import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, expect, it, vi } from 'vitest';

import type { BinanceCoinResult } from '@/api/finance';
import { stubFetch } from '@/test-utils';

import BinanceImport from './BinanceImport';

const show = (answer: Parameters<typeof stubFetch>[0]) => {
  const seen = stubFetch(answer);
  const view = render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <BinanceImport />
    </QueryClientProvider>,
  );
  return { seen, view };
};

afterEach(() => vi.unstubAllGlobals());

/** Spec 034 test 9. */
it('draws nothing where there is no key', async () => {
  const { seen, view } = show(() => ({ status: 404, body: {} }));
  await waitFor(() => expect(seen).toHaveLength(1));
  expect(view.container).toBeEmptyDOMElement();
});

it('says what came in, and a balance the purchases do not explain', async () => {
  const coins: BinanceCoinResult[] = [
    { ticker: 'BTC', added: 2, quantity: 0.2997, held: 0.2997, problem: null },
    { ticker: 'ETH', added: 0, quantity: 1, held: 1.5, problem: null },
    { ticker: 'SOL', added: 0, quantity: 0, held: 3, problem: 'Nada foi importado.' },
  ];
  show((request) => ({ body: request.method === 'POST' ? coins : { imported: false } }));

  await userEvent.click(await screen.findByRole('button', { name: 'Importar da Binance' }));

  await screen.findByRole('list', { name: 'Resultado da Binance' });
  expect(screen.getAllByRole('listitem').map((item) => item.textContent)).toEqual([
    'BTC: 2 movimentações novas, 0,2997 na carteira',
    'ETH: nada novo. A Binance mostra 1,5 e as compras e vendas somam 1: depósitos, saques e Earn não são importados.',
    'SOL: Nada foi importado.',
  ]);
});

it('shows why the key was refused', async () => {
  show((request) =>
    request.method === 'POST' ? { status: 502, body: { detail: 'A Binance recusou a chave de acesso.' } } : { body: { imported: true } },
  );
  await userEvent.click(await screen.findByRole('button', { name: 'Atualizar Binance' }));
  expect(await screen.findByText('A Binance recusou a chave de acesso.')).toBeInTheDocument();
});
