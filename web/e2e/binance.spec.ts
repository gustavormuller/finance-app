import { expect, test } from '@playwright/test';

import { devLogin, uniqueEmail } from './support';

/**
 * Spec 034 E2E test 10, against `pluggy-stub.mjs`, which answers as Binance too. The import starts a
 * market-data sync, so this file runs in a project of its own, after `yahoo` (playwright.config.ts).
 */
test('the owner imports from Binance and the coin is a position', async ({ page }) => {
  await devLogin(page, uniqueEmail('e2e-binance'), 'Ada Lovelace');
  await page.goto('/investments');

  const binance = page.getByRole('region', { name: 'Binance' });
  await binance.getByRole('button', { name: 'Importar da Binance' }).click();
  await expect(binance.getByRole('listitem')).toHaveText('E2ECOIN: 2 movimentações novas, 29,97 na carteira');
  await expect(page.getByRole('region', { name: 'Posições' })).toContainText('E2ECOIN');

  await expect(binance.getByRole('button')).toHaveCount(0);

  // 037: imported and with nothing wrong, the card is gone on the next visit.
  await page.reload();
  await expect(page.getByRole('region', { name: 'Posições' })).toContainText('E2ECOIN');
  await expect(binance).toHaveCount(0);
});
