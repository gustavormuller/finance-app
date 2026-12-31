import { BENCHMARK_DASH, lineColourOf } from '@/lib/chart';

/** A sample of a line, beside its name: thick and solid for the portfolio, dashed for a benchmark. */
export default function LineSwatch({ series }: { series: string }) {
  const portfolio = series === 'portfolio';

  return (
    <svg aria-hidden="true" width="18" height="8" viewBox="0 0 18 8" className="shrink-0">
      <line
        x1="0"
        y1="4"
        x2="18"
        y2="4"
        stroke={lineColourOf(series)}
        strokeWidth={portfolio ? 4 : 2.5}
        strokeDasharray={portfolio ? undefined : BENCHMARK_DASH}
      />
    </svg>
  );
}
