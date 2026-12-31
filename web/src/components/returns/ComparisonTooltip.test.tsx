import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';

import ComparisonTooltip from './ComparisonTooltip';

/** Spec 038 test 5. */
describe('ComparisonTooltip', () => {
  it('names each line beside its colour, the portfolio first and in bold', () => {
    render(
      <ComparisonTooltip
        active
        label="2026-08-31"
        payload={[
          { dataKey: 'CDI', value: 103.21 },
          { dataKey: 'IVVB11', value: 107.12 },
          { dataKey: 'portfolio', value: 105.12 },
        ]}
      />,
    );

    const rows = screen.getAllByRole('listitem');
    expect(rows.map((row) => row.textContent)).toEqual(['Carteira105,12', 'CDI103,21', 'S&P 500 (IVVB11)107,12']);
    expect(rows[0]).toHaveClass('font-bold');
    expect(rows.map((row) => row.querySelector('line')?.getAttribute('stroke'))).toEqual([
      'var(--primary)',
      'var(--chart-2)',
      'var(--chart-5)',
    ]);
    expect(rows[0]?.querySelector('line')).not.toHaveAttribute('stroke-dasharray');
    expect(rows[1]?.querySelector('line')).toHaveAttribute('stroke-dasharray');
    expect(screen.getByText('31/08/2026')).toBeInTheDocument();
  });

  it('draws nothing until a date is under the pointer', () => {
    const { container } = render(<ComparisonTooltip active={false} payload={[]} />);

    expect(container).toBeEmptyDOMElement();
  });
});
