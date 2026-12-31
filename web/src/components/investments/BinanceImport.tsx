import { useMutation, useQueryClient } from '@tanstack/react-query';
import { RefreshCw } from 'lucide-react';

import { api, type BinanceCoinResult } from '@/api/finance';
import Alert from '@/components/Alert';
import Card from '@/components/Card';
import SectionHeading from '@/components/dashboard/SectionHeading';
import { Button } from '@/components/ui/button';
import { refusalMessage } from '@/lib/refusal';
import { cn } from '@/lib/utils';

import { useBinance } from './queries';

/**
 * "Binance" (034): the first import and what it brought. Once imported the job does the rest, and
 * the card is only back to say what its last run could not do (037). Nothing where there is no key.
 */
export default function BinanceImport(): React.JSX.Element | null {
  const queryClient = useQueryClient();
  const binance = useBinance();
  const run = useMutation({
    mutationFn: api.importBinance,
    onSuccess: () => queryClient.invalidateQueries(),
  });

  if (!binance.data) {
    return null;
  }

  const { imported, problems } = binance.data;

  if (imported && !run.isPending && !run.data && problems.length === 0) {
    return null;
  }

  return (
    <Card aria-labelledby="binance-heading" className="grid gap-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="grid gap-1">
          <SectionHeading id="binance-heading">Binance</SectionHeading>
          <p className="text-muted-foreground text-sm">
            {imported
              ? 'As compras e vendas novas entram sozinhas, junto com a atualização dos bancos.'
              : 'Traga suas compras e vendas. O aplicativo só pode ler a sua conta.'}
          </p>
        </div>
        {(!imported || run.isPending) && (
          <Button disabled={run.isPending} onClick={() => run.mutate()}>
            <RefreshCw aria-hidden="true" className={cn(run.isPending && 'animate-spin')} />
            {run.isPending ? 'Lendo…' : 'Importar da Binance'}
          </Button>
        )}
      </div>

      {imported && !run.data && problems.length > 0 && (
        <Alert>
          {problems.map((problem) => (
            <span key={problem} className="block">
              {problem}
            </span>
          ))}
        </Alert>
      )}

      {run.error && <Alert>{refusalMessage(run.error)}</Alert>}

      {run.data?.length === 0 && <p className="text-sm">Nenhuma moeda com valor acima de R$ 10,00.</p>}
      {run.data && run.data.length > 0 && (
        <ul aria-label="Resultado da Binance" className="grid gap-1.5 text-sm">
          {run.data.map((coin) => (
            <li key={coin.ticker}>
              <strong className="font-semibold">{coin.ticker}</strong>: {outcome(coin)}
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}

const amount = (quantity: number) => quantity.toLocaleString('pt-BR', { maximumFractionDigits: 8 });

function outcome({ added, held, problem, warning }: BinanceCoinResult): string {
  if (problem) {
    return problem;
  }

  const news = added === 0 ? 'nada novo' : added === 1 ? '1 movimentação nova' : `${added} movimentações novas`;

  return warning ? `${news}. ${warning}` : `${news}, ${amount(held)} na carteira`;
}
