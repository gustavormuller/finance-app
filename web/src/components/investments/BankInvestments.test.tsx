import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';

import type { BankInvestment } from '@/api/finance';
import { stubFetch } from '@/test-utils';

import BankInvestments from './BankInvestments';

const cdb: BankInvestment = {
  id: 'i1', bank: 'Banco Azul', name: 'CDB', rate: 120, rateType: 'CDI', dueDate: '2028-12-21',
  invested: 1000, value: 1050.26, gain: 50.26, date: '2026-12-31',
};

const show = (investments: BankInvestment[], total: number) => {
  const seen = stubFetch(() => ({ body: { total, investments } }));
  const view = render(
    <QueryClientProvider client={new QueryClient({ defaultOptions: { queries: { retry: false } } })}>
      <BankInvestments />
    </QueryClientProvider>,
  );
  return { seen, view };
};

afterEach(() => vi.unstubAllGlobals());

const plain = (element: HTMLElement) => (element.textContent ?? '').replace(/\u00a0/g, ' ');

/** Spec 033 test 7. */
it('groups by bank, with the rate, the due date, the value and the gain', async () => {
  show([cdb, { ...cdb, id: 'i2', bank: 'Banco Verde', rate: 6.5, rateType: 'IPCA', dueDate: null, invested: null, gain: null, value: 10 }], 1060.26);

  const azul = await screen.findByRole('list', { name: 'Renda fixa em Banco Azul' });
  const row = plain(within(azul).getByRole('listitem'));
  expect(row).toContain('CDB · 120% do CDI');
  expect(row).toContain('vence em 21/12/2028');
  expect(row).toContain('R$ 1.050,26');
  expect(row).toMatch(/50,26 \(.*5,0/);
  expect(plain(screen.getByRole('list', { name: 'Renda fixa em Banco Verde' }))).toBe('CDBR$ 10,00');
  expect(plain(screen.getByTestId('bank-investments-total'))).toBe('R$ 1.060,26');
});

it('draws nothing when the banks hold nothing', async () => {
  const { seen, view } = show([], 0);
  await waitFor(() => expect(seen).toHaveLength(1));
  expect(view.container).toBeEmptyDOMElement();
});
