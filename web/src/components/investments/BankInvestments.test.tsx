import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor, within } from '@testing-library/react';
import { afterEach, expect, it, vi } from 'vitest';

import type { BankInvestment } from '@/api/finance';
import { stubFetch } from '@/test-utils';

import BankInvestments from './BankInvestments';

const cdb: BankInvestment = {
  id: 'i1', bank: 'Banco Azul', name: 'CDB', rate: 120, rateType: 'CDI', dueDate: '2028-12-21',
  invested: 1000, value: 1050.26, gain: 50.26, date: '2026-12-31', deposits: 1,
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

/** Spec 037 web test 4. */
it('says how many deposits a line has and when the first is due', async () => {
  show([{ ...cdb, deposits: 4, dueDate: '2028-09-14' }, { ...cdb, id: 'i2', bank: 'Banco Verde', deposits: 3, dueDate: null }], 2100.52);

  const azul = await screen.findByRole('list', { name: 'Renda fixa em Banco Azul' });
  expect(plain(azul)).toContain('4 depósitos · o primeiro vence em 14/09/2028');
  const verde = plain(screen.getByRole('list', { name: 'Renda fixa em Banco Verde' }));
  expect(verde).toContain('3 depósitos');
  expect(verde).not.toContain('vence');
});

it('draws nothing when the banks hold nothing', async () => {
  const { seen, view } = show([], 0);
  await waitFor(() => expect(seen).toHaveLength(1));
  expect(view.container).toBeEmptyDOMElement();
});
