import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';

import type { BankAccount, BankSyncResult } from '@/api/finance';
import { account, renderAt, stubAccountsApi, type AccountsApi } from '@/routes/accounts-fixtures';

const mine = account('acc-1', 'Minha conta');
const euros = account('acc-2', 'Viagem', { currency: 'EUR' });

function bank(id: string, change: Partial<BankAccount> = {}): BankAccount {
  return {
    externalId: id,
    bank: 'Banco Azul',
    name: 'Conta Azul',
    type: 'Checking',
    lastDigits: '3456',
    balance: 1000,
    currency: 'BRL',
    readAt: '2026-03-11T12:00:00Z',
    accountId: null,
    ...change,
  };
}

const result = (change: Partial<BankSyncResult>): BankSyncResult => ({
  accountId: 'acc-1',
  accountName: 'Minha conta',
  batchId: null,
  added: 0,
  removed: 0,
  invalid: 0,
  pending: 0,
  laterInstalments: 0,
  problem: null,
  ...change,
});

const section = () => screen.findByRole('region', { name: 'Bancos conectados' });

/** Specs 030 and 031, "UI behaviour". */
describe('BankSync', () => {
  afterEach(() => vi.unstubAllGlobals());

  it('shows nothing where there is no bank connection', async () => {
    const seen = stubAccountsApi({ accounts: [mine] });
    renderAt('/accounts');

    await screen.findByRole('list', { name: 'Suas contas' });
    await waitFor(() => expect(seen.some((request) => request.url === '/api/bank-sync/accounts')).toBe(true));
    expect(screen.queryByText('Bancos conectados')).not.toBeInTheDocument();
  });

  it('creates an account from the bank, or links one of the same currency that is still free', async () => {
    const user = userEvent.setup();
    const state: AccountsApi = {
      accounts: [mine, euros],
      banks: { accounts: [bank('b-1'), bank('c-1', { type: 'CreditCard', name: 'Cartão Azul' })], problems: [] },
    };
    const seen = stubAccountsApi(state, (request) => {
      if (request.method !== 'PUT') {
        return undefined;
      }
      const id = request.url.includes('c-1') ? 'c-1' : 'b-1';
      state.banks!.accounts = state.banks!.accounts.map((each) =>
        each.externalId === id ? { ...each, accountId: id === 'b-1' ? 'acc-1' : 'acc-9' } : each,
      );
      return { body: {} };
    });
    renderAt('/accounts');

    const banks = await section();
    // Nothing is linked, so there is nothing to update yet.
    expect(within(banks).getByRole('button', { name: 'Atualizar bancos' })).toBeDisabled();

    await user.click(within(banks).getByRole('button', { name: 'Criar conta “Banco Azul cartão”' }));
    await waitFor(() => expect(within(banks).queryByText(/Cartão Azul/)).not.toBeInTheDocument());

    const choice = within(banks).getByRole('combobox', { name: 'Vincular Conta Azul a uma conta existente' });
    expect(within(choice).getAllByRole('option').map((option) => option.textContent)).toEqual([
      'Vincular a uma conta existente',
      'Minha conta',
    ]);
    await user.selectOptions(choice, 'Minha conta');

    await waitFor(() => expect(within(banks).queryByText(/Conta Azul/)).not.toBeInTheDocument());
    expect(seen.filter((request) => request.method === 'PUT')).toEqual([
      { method: 'PUT', url: '/api/bank-sync/accounts/c-1/link', body: { create: { name: 'Banco Azul cartão' } } },
      { method: 'PUT', url: '/api/bank-sync/accounts/b-1/link', body: { accountId: 'acc-1' } },
    ]);
  });

  it('says what an update brought to each account and leads to a file in review', async () => {
    const user = userEvent.setup();
    stubAccountsApi(
      { accounts: [mine], banks: { accounts: [bank('b-1', { accountId: 'acc-1' })], problems: [] } },
      (request) =>
        request.method === 'POST'
          ? {
              body: [
                result({ batchId: 'batch-1', problem: 'Há uma importação em revisão nesta conta.' }),
                result({ accountId: 'acc-3', accountName: 'Cartão', added: 12, removed: 1, laterInstalments: 90.5 }),
                result({ accountId: 'acc-4', accountName: 'Outro', pending: 3 }),
              ],
            }
          : undefined,
    );
    const router = renderAt('/accounts');

    const banks = await section();
    await user.click(within(banks).getByRole('button', { name: 'Atualizar bancos' }));

    const lines = await within(banks).findAllByTestId('bank-sync-result');
    expect(lines.map((line) => line.textContent)).toEqual([
      'Minha conta: Há uma importação em revisão nesta conta. Revisar',
      expect.stringMatching(/^Cartão: 12 novos, 1 removido · R\$\s90,50 em parcelas futuras$/),
      'Outro: nada novo, 3 pendentes',
    ]);

    await user.click(within(lines[0]!).getByRole('link', { name: 'Revisar Minha conta' }));
    await waitFor(() => expect(router.state.location.pathname).toBe('/accounts/acc-1'));
    expect(router.state.location.search).toEqual({ tab: 'import' });
  });

  it('shows the refusal of an expired key', async () => {
    const refusal = 'O Pluggy recusou a chave de acesso.';
    stubAccountsApi({ accounts: [mine] }, (_request, url) =>
      url.pathname === '/api/bank-sync/accounts' ? { status: 502, body: { detail: refusal } } : undefined,
    );
    renderAt('/accounts');
    expect(await screen.findByText(refusal)).toBeInTheDocument();
  });

  it('names a bank that did not answer beside the ones that did', async () => {
    stubAccountsApi({
      accounts: [mine],
      banks: { accounts: [bank('b-1', { accountId: 'acc-1' })], problems: ['Banco Verde'] },
    });
    renderAt('/accounts');

    const banks = await section();
    expect(banks).toHaveTextContent('Não foi possível ler agora: Banco Verde.');
    expect(banks).toHaveTextContent(/Banco Azul: lido em 11\/03\/2026/);
  });
});
