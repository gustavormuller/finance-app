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

/** 034 test 9 and 037 web test 6: the button before the first import, none after. */
it('says what came in, and a balance the purchases do not explain', async () => {
  const coins: BinanceCoinResult[] = [
    { ticker: 'BTC', added: 2, quantity: 0.2997, held: 0.2997, problem: null, warning: null },
    { ticker: 'ETH', added: 0, quantity: 1, held: 1.5, problem: null, warning: 'Não bate.' },
    { ticker: 'SOL', added: 0, quantity: 0, held: 3, problem: 'Nada foi importado.', warning: null },
  ];
  let imported = false;
  show((request) => ({ body: request.method === 'POST' ? coins : { imported, problems: [] } }));

  const button = await screen.findByRole('button', { name: 'Importar da Binance' });
  imported = true;
  await userEvent.click(button);

  await screen.findByRole('list', { name: 'Resultado da Binance' });
  expect(screen.getAllByRole('listitem').map((item) => item.textContent)).toEqual([
    'BTC: 2 movimentações novas, 0,2997 na carteira',
    'ETH: nada novo. Não bate.',
    'SOL: Nada foi importado.',
  ]);
  await waitFor(() => expect(screen.queryByRole('button')).not.toBeInTheDocument());
});

it('shows why the key was refused', async () => {
  show((request) =>
    request.method === 'POST'
      ? { status: 502, body: { detail: 'A Binance recusou a chave de acesso.' } }
      : { body: { imported: false, problems: [] } },
  );
  await userEvent.click(await screen.findByRole('button', { name: 'Importar da Binance' }));
  expect(await screen.findByText('A Binance recusou a chave de acesso.')).toBeInTheDocument();
});

/** Spec 037 web test 6. */
it('is gone once imported and nothing is wrong', async () => {
  const { seen, view } = show(() => ({ body: { imported: true, problems: [] } }));
  await waitFor(() => expect(seen).toHaveLength(1));
  expect(view.container).toBeEmptyDOMElement();
});

it('comes back with the problems of the last run, and no button', async () => {
  show(() => ({ body: { imported: true, problems: ['BTC: A Binance mostra 1 e as compras e vendas somam 2.'] } }));

  expect(await screen.findByRole('alert')).toHaveTextContent('BTC: A Binance mostra 1');
  expect(screen.getByRole('region', { name: 'Binance' })).toBeInTheDocument();
  expect(screen.queryByRole('button')).not.toBeInTheDocument();
});
