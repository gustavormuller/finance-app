import { useMutation, useQueryClient } from '@tanstack/react-query';
import { Link } from '@tanstack/react-router';
import { RefreshCw } from 'lucide-react';

import { api, type Account, type BankAccount, type BankLink, type BankSyncResult } from '@/api/finance';
import Alert from '@/components/Alert';
import Card from '@/components/Card';
import { selectClasses } from '@/components/FormField';
import { Button } from '@/components/ui/button';
import { accountTypeLabels } from '@/lib/labels';
import { formatMoney } from '@/lib/money';
import { refusalMessage } from '@/lib/refusal';
import { cn } from '@/lib/utils';

import { useBankAccounts } from './queries';

const when = new Intl.DateTimeFormat('pt-BR', { dateStyle: 'short', timeStyle: 'short' });

/**
 * "Bancos conectados" (030): the accounts still to be linked, the update, and what it
 * brought to each account. Nothing at all where the API knows no bank connection.
 */
export default function BankSync({ accounts }: { accounts: Account[] }): React.JSX.Element | null {
  const queryClient = useQueryClient();
  const banks = useBankAccounts();

  const link = useMutation({
    mutationFn: ({ externalId, to }: { externalId: string; to: BankLink }) => api.linkBankAccount(externalId, to),
    onSuccess: () =>
      Promise.all([
        queryClient.invalidateQueries({ queryKey: ['bank-accounts'] }),
        queryClient.invalidateQueries({ queryKey: ['accounts'] }),
        queryClient.invalidateQueries({ queryKey: ['dashboard'] }),
      ]),
  });

  const sync = useMutation({
    mutationFn: api.syncBanks,
    onSuccess: () => queryClient.invalidateQueries({ queryKey: ['imports'] }),
  });

  if (!banks.data && !banks.isError) {
    return null;
  }

  const listed = banks.data?.accounts ?? [];
  const unlinked = listed.filter((each) => each.accountId === null);
  const linkedIds = new Set(listed.map((each) => each.accountId));
  const failure = link.error ?? sync.error ?? banks.error;
  const busy = link.isPending || sync.isPending;

  return (
    <Card aria-labelledby="banks-heading" className="grid gap-4">
      <div className="flex flex-wrap items-center justify-between gap-3">
        <div className="grid gap-1">
          <h3 id="banks-heading" className="text-lg font-semibold">
            Bancos conectados
          </h3>
          <p className="text-muted-foreground text-sm">{readLine(listed)}</p>
        </div>
        <Button disabled={busy || linkedIds.size === 0 || unlinked.length === listed.length} onClick={() => sync.mutate()}>
          <RefreshCw aria-hidden="true" className={cn(sync.isPending && 'animate-spin')} />
          {sync.isPending ? 'Atualizando…' : 'Atualizar bancos'}
        </Button>
      </div>

      {failure && <Alert>{refusalMessage(failure)}</Alert>}
      {banks.data && banks.data.problems.length > 0 && (
        <p className="text-destructive text-sm">Não foi possível ler agora: {banks.data.problems.join(', ')}.</p>
      )}

      {unlinked.length > 0 && (
        <ul aria-label="Contas do banco sem vínculo" className="grid gap-3">
          {unlinked.map((each) => (
            <Unlinked
              key={each.externalId}
              bank={each}
              candidates={accounts.filter((own) => own.currency === each.currency && !linkedIds.has(own.id))}
              busy={busy}
              onLink={(to) => link.mutate({ externalId: each.externalId, to })}
            />
          ))}
        </ul>
      )}

      {sync.data && (
        <ul aria-label="Resultado da atualização" className="grid gap-1.5 text-sm">
          {sync.data.map((each) => (
            <li key={each.accountId} data-testid="bank-sync-result">
              <strong className="font-semibold">{each.accountName}</strong>: {outcome(each)}
              {each.batchId && (
                <>
                  {' '}
                  <Link
                    to="/accounts/$accountId"
                    params={{ accountId: each.accountId }}
                    search={{ tab: 'import' }}
                    aria-label={`Revisar ${each.accountName}`}
                    className="text-primary font-semibold underline-offset-4 hover:underline"
                  >
                    Revisar
                  </Link>
                </>
              )}
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}

function Unlinked({
  bank,
  candidates,
  busy,
  onLink,
}: {
  bank: BankAccount;
  candidates: Account[];
  busy: boolean;
  onLink: (to: BankLink) => void;
}) {
  // The bank's own account names are product names; its name is what tells two apart here.
  const name = bank.type === 'CreditCard' ? `${bank.bank} cartão` : bank.bank;

  return (
    <li className="bg-secondary flex flex-wrap items-center justify-between gap-3 rounded-2xl p-3.5">
      <div className="min-w-0 text-sm">
        <p className="font-semibold">{bank.name}</p>
        <p className="text-muted-foreground">
          {bank.bank} · {accountTypeLabels[bank.type]}
          {bank.lastDigits && ` · final ${bank.lastDigits}`} · {formatMoney(bank.balance, bank.currency)}
        </p>
      </div>
      <div className="flex flex-wrap items-center gap-2">
        <Button size="sm" disabled={busy} onClick={() => onLink({ create: { name } })}>
          Criar conta “{name}”
        </Button>
        {candidates.length > 0 && (
          <select
            aria-label={`Vincular ${bank.name} a uma conta existente`}
            className={cn(selectClasses, 'w-auto')}
            value=""
            disabled={busy}
            onChange={(event) => onLink({ accountId: event.target.value })}
          >
            <option value="">Vincular a uma conta existente</option>
            {candidates.map((own) => (
              <option key={own.id} value={own.id}>
                {own.name}
              </option>
            ))}
          </select>
        )}
      </div>
    </li>
  );
}

/** Each bank once, with when Pluggy last read it. */
function readLine(accounts: BankAccount[]): string {
  const read = new Map(accounts.map((each) => [each.bank, each.readAt]));

  return [...read]
    .map(([bank, at]) => (at ? `${bank}: lido em ${when.format(new Date(at))}` : `${bank}: ainda não lido`))
    .join(' · ');
}

const count = (value: number, one: string, many: string) => (value === 0 ? [] : [`${value} ${value === 1 ? one : many}`]);

/** "12 novos, 3 pendentes". The rows already here are no news, so they are not mentioned. */
function outcome({ ready, invalid, pending, problem }: BankSyncResult): string {
  if (problem) {
    return problem;
  }

  return [
    ...(ready + invalid === 0 ? ['nada novo'] : count(ready, 'novo', 'novos')),
    ...count(invalid, 'inválido', 'inválidos'),
    ...count(pending, 'pendente', 'pendentes'),
  ].join(', ');
}
