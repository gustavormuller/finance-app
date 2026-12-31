import type { BankInvestment } from '@/api/finance';
import Alert from '@/components/Alert';
import Card from '@/components/Card';
import SectionHeading from '@/components/dashboard/SectionHeading';
import { formatDate } from '@/lib/labels';
import { formatMoney, formatPercent, formatSignedMoney } from '@/lib/money';
import { signTone } from '@/lib/rates';
import { cn } from '@/lib/utils';

import { useBankInvestments } from './queries';

/**
 * "Renda fixa nos bancos" (033): what the linked banks hold behind their cofrinhos, as they
 * report it. Every figure is the API's. Nothing at all where there is none.
 */
export default function BankInvestments(): React.JSX.Element | null {
  const held = useBankInvestments();

  if (held.isError) {
    return <Alert>Não foi possível carregar a renda fixa dos bancos. Recarregue a página para tentar de novo.</Alert>;
  }

  if (!held.data || held.data.investments.length === 0) {
    return null;
  }

  const banks = [...new Set(held.data.investments.map((each) => each.bank))];

  return (
    <Card aria-labelledby="bank-investments-heading" className="grid gap-4">
      <div className="grid gap-1">
        <SectionHeading id="bank-investments-heading">Renda fixa nos bancos</SectionHeading>
        <p data-testid="bank-investments-total" className="font-display text-2xl font-semibold tabular-nums">
          {formatMoney(held.data.total)}
        </p>
        <p className="text-muted-foreground text-sm">
          Cofrinhos, caixinhas e CDBs, já com os impostos descontados. O banco não informa o nome que você deu a cada um nem
          de qual deles é cada depósito: os de mesma taxa no mesmo banco aparecem juntos.
        </p>
      </div>

      {banks.map((bank) => (
        <div key={bank}>
          <h4 className="font-semibold">{bank}</h4>
          <ul aria-label={`Renda fixa em ${bank}`}>
            {held.data.investments
              .filter((each) => each.bank === bank)
              .map((each) => (
                <li key={each.id} className="flex items-baseline justify-between gap-4 border-t py-2.5">
                  <span className="min-w-0">
                    <span className="block text-sm font-semibold">{describe(each)}</span>
                    {(each.dueDate || each.deposits > 1) && (
                      <span className="text-muted-foreground block text-xs">{terms(each)}</span>
                    )}
                  </span>
                  <span className="text-right whitespace-nowrap tabular-nums">
                    <span className="block text-sm font-semibold">{formatMoney(each.value)}</span>
                    {each.gain !== null && each.invested !== null && (
                      <span className={cn('block text-xs', signTone(each.gain))}>
                        {formatSignedMoney(each.gain)}
                        {each.invested > 0 && ` (${formatPercent(each.gain / each.invested)})`}
                      </span>
                    )}
                  </span>
                </li>
              ))}
          </ul>
        </div>
      ))}
    </Card>
  );
}

/** "4 depósitos · o primeiro vence em 14/09/2028", or a single one's due date. */
function terms({ deposits, dueDate }: BankInvestment): string {
  if (deposits === 1) {
    return `vence em ${formatDate(dueDate!)}`;
  }

  return dueDate ? `${deposits} depósitos · o primeiro vence em ${formatDate(dueDate)}` : `${deposits} depósitos`;
}

/** "CDB · 120% do CDI". Any other kind of rate is left out rather than misread. */
function describe({ name, rate, rateType }: BankInvestment): string {
  return rate !== null && (rateType === 'CDI' || rateType === 'SELIC')
    ? `${name} · ${rate.toLocaleString('pt-BR')}% ${rateType === 'CDI' ? 'do CDI' : 'da Selic'}`
    : name;
}
