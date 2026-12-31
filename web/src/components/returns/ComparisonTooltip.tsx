import { tooltipProps } from '@/lib/chart';
import { benchmarkLabel, formatDate } from '@/lib/labels';
import { formatIndex } from '@/lib/rates';
import { cn } from '@/lib/utils';

import LineSwatch from './LineSwatch';

/** What Recharts hands a custom tooltip, as far as this one reads it. */
interface Props {
  active?: boolean | undefined;
  label?: unknown;
  payload?: readonly { dataKey?: unknown; value?: unknown }[] | undefined;
}

/** Every visible line on the date under the pointer, the portfolio first (038, decision 3). */
export default function ComparisonTooltip({ active, label, payload }: Props) {
  if (!active || !payload?.length) {
    return null;
  }

  const rows = payload
    .map(({ dataKey, value }) => ({ key: String(dataKey), value: Number(value) }))
    .sort((a, b) => Number(b.key === 'portfolio') - Number(a.key === 'portfolio'));

  return (
    <div style={tooltipProps.contentStyle} className="text-foreground px-3 py-2">
      <p style={tooltipProps.labelStyle}>{formatDate(String(label))}</p>
      <ul className="grid gap-1">
        {rows.map(({ key, value }) => (
          <li key={key} className={cn('flex items-center gap-2', key === 'portfolio' && 'font-bold')}>
            <LineSwatch series={key} />
            <span>{key === 'portfolio' ? 'Carteira' : benchmarkLabel(key)}</span>
            <span className="ml-auto pl-3 tabular-nums">{formatIndex(value)}</span>
          </li>
        ))}
      </ul>
    </div>
  );
}
