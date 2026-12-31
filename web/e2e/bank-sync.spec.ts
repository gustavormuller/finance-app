import { expect, test, type Page } from '@playwright/test';

import { devLogin, showTransactionsBetween, uniqueEmail } from './support';

const banks = (page: Page) => page.getByRole('region', { name: 'Bancos conectados' });

const accountCard = (page: Page, name: string) =>
  page.getByRole('listitem').filter({ has: page.getByRole('link', { name, exact: true }) });

/** Spec 031 E2E test 10, against `pluggy-stub.mjs`. */
test('the owner links the bank and both balances are there, with nothing to confirm', async ({ page }) => {
  await devLogin(page, uniqueEmail('e2e-bank-sync'), 'Ada Lovelace');
  await page.goto('/accounts');

  await expect(banks(page)).toContainText('Banco Azul: lido em 13/03/2026');
  await expect(banks(page).getByRole('button', { name: 'Atualizar bancos' })).toBeDisabled();
  await banks(page).getByRole('button', { name: 'Criar conta “Banco Azul”' }).click();
  await expect(accountCard(page, 'Banco Azul').getByTestId('amount')).toHaveText('+2.000,00');

  // What is owed now: not the payment of an older bill, nor the instalment of a later one.
  await banks(page).getByRole('button', { name: 'Criar conta “Banco Azul cartão”' }).click();
  await expect(accountCard(page, 'Banco Azul cartão').getByTestId('amount')).toHaveText('−80,50');
  await expect(banks(page).getByRole('list', { name: 'Contas do banco sem vínculo' })).toHaveCount(0);

  await banks(page).getByRole('button', { name: 'Atualizar bancos' }).click();
  await expect(banks(page).getByTestId('bank-sync-result')).toHaveText([
    'Banco Azul: nada novo, 1 pendente',
    /^Banco Azul cartão: nada novo · R\$\s100,00 em parcelas futuras$/,
  ]);

  // Two equal purchases on one day are two transactions, and a card bill is the owner's own money.
  await page.goto('/transactions');
  await showTransactionsBetween(page, '2026-03-01', '2026-03-31');
  await expect(page.getByRole('row', { name: /Padaria Central/ })).toHaveCount(2);
  await expect(page.getByRole('row', { name: /Pagamento de fatura/ })).toContainText('Transferência');
  await expect(page.getByRole('row', { name: /Pagamento de fatura/ })).toContainText('10/03/2026');
  await expect(page.getByRole('row', { name: /Farmácia/ })).toHaveCount(1);
  // Filed by the bank's own categories (032).
  await expect(page.getByRole('row', { name: /Padaria Central/ }).first()).toContainText('Alimentação');
  await expect(page.getByRole('row', { name: /Farmácia/ })).toContainText('Saúde');
  await expect(page.getByRole('row', { name: /Loja de Móveis/ })).toHaveCount(0);

  // The cofrinho: the money a transfer took out of the account (spec 033 E2E test 8).
  await page.goto('/investments');
  const held = page.getByRole('list', { name: 'Renda fixa em Banco Azul' });
  await expect(held).toContainText('CDB · 120% do CDI');
  await expect(held).toContainText('1.050,25');
  // 037: with no position at all, it is still what is invested.
  await expect(page.getByTestId('holdings-total')).toHaveText(/1\.050,25/);
  await expect(page.getByTestId('allocation-FixedIncome')).toContainText('Renda fixa');
  await page.goto('/');
  await expect(page.getByTestId('hero-cards')).toContainText('80,50');
  await expect(page.getByTestId('hero-invested')).toContainText('1.050,25');
});
