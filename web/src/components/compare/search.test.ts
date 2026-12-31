import { describe, expect, it } from 'vitest';

import { compareBenchmarks } from '@/lib/labels';

import { seriesKeys } from './search';

/** Spec 038 test 6: of the two interest rates only the CDI is offered. */
describe('SELIC', () => {
  it('is not offered, and an address that names it opens without it', () => {
    expect(compareBenchmarks.map((benchmark) => benchmark.code)).toEqual(['CDI', 'IPCA', 'USDBRL', 'IVVB11']);
    expect(seriesKeys('benchmark:CDI,benchmark:SELIC,benchmark:IPCA')).toEqual(['benchmark:CDI', 'benchmark:IPCA']);
  });
});
