import { expect, test, type Page } from '@playwright/test';

import { commitImport, devLogin, importStep, showTransactionsBetween, uniqueEmail } from './support';

const banks = (page: Page) => page.getByRole('region', { name: 'Bancos conectados' });

const accountCard = (page: Page, name: string) =>
  page.getByRole('listitem').filter({ has: page.getByRole('link', { name, exact: true }) });

/** Spec 030 E2E test 17, against `pluggy-stub.mjs`. */
test('the owner links the bank, updates, reviews and ends at the bank’s balance', async ({ page }) => {
  await devLogin(page, uniqueEmail('e2e-bank-sync'), 'Ada Lovelace');
  await page.goto('/accounts');

  await expect(banks(page)).toContainText('Banco Azul: lido em 13/03/2026');
  await expect(banks(page).getByRole('button', { name: 'Atualizar bancos' })).toBeDisabled();
  await banks(page).getByRole('button', { name: 'Criar conta “Banco Azul”' }).click();
  await expect(accountCard(page, 'Banco Azul')).toContainText('Conta corrente');
  await banks(page).getByRole('button', { name: 'Criar conta “Banco Azul cartão”' }).click();
  await expect(accountCard(page, 'Banco Azul cartão')).toContainText('Cartão de crédito');
  await expect(banks(page).getByRole('list', { name: 'Contas do banco sem vínculo' })).toHaveCount(0);

  await banks(page).getByRole('button', { name: 'Atualizar bancos' }).click();
  const results = banks(page).getByTestId('bank-sync-result');
  await expect(results).toHaveText(['Banco Azul: 4 novos, 1 pendente Revisar', 'Banco Azul cartão: 1 novo Revisar']);

  // The account: the card bill came in as the owner's own money, on the day it was in Brazil.
  await results.getByRole('link', { name: 'Revisar Banco Azul', exact: true }).click();
  await page.getByRole('button', { name: 'Continuar a revisão' }).click();
  await expect(page.getByTestId('preview-counts')).toHaveText(/4 prontas · 0 duplicadas · 0 inválidas · 4 a importar/);
  const bill = importStep(page).getByTestId('staged-row-Ready').filter({ hasText: 'Pagamento de fatura' });
  await expect(bill.getByTestId('bank-marker')).toBeVisible();
  await expect(bill.getByRole('combobox')).toHaveValue(/.+/);
  await expect(bill).toContainText('10/03/2026');
  await commitImport(page);
  await expect(accountCard(page, 'Banco Azul').getByTestId('amount')).toHaveText('+2.000,00');

  // The card's purchase is money out.
  await accountCard(page, 'Banco Azul cartão').getByRole('link').click();
  await page.getByRole('button', { name: 'Continuar a revisão' }).click();
  await commitImport(page);
  await expect(accountCard(page, 'Banco Azul cartão').getByTestId('amount')).toHaveText('−80,50');

  await banks(page).getByRole('button', { name: 'Atualizar bancos' }).click();
  await expect(results).toHaveText(['Banco Azul: nada novo, 1 pendente', 'Banco Azul cartão: nada novo']);

  // Two equal purchases on one day are two transactions.
  await page.goto('/transactions');
  await showTransactionsBetween(page, '2026-03-01', '2026-03-31');
  await expect(page.getByRole('row', { name: /Padaria Central/ })).toHaveCount(2);
  await expect(page.getByRole('row', { name: /Pagamento de fatura/ })).toContainText('Transferência');
});
