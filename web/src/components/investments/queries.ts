import { useQuery } from '@tanstack/react-query';

import { api, ApiError } from '@/api/finance';

/**
 * Every investments query sits under `['investments']`: a movement write changes the positions,
 * the summary and the daily series at once, so one invalidation refreshes them all.
 */
export const INVESTMENTS = ['investments'] as const;

export function usePositions() {
  return useQuery({ queryKey: [...INVESTMENTS, 'positions'], queryFn: api.listPositions });
}

export function usePortfolioSummary() {
  return useQuery({ queryKey: [...INVESTMENTS, 'summary'], queryFn: api.portfolioSummary });
}

/** What the linked banks hold (033). */
export function useBankInvestments() {
  return useQuery({ queryKey: [...INVESTMENTS, 'bank'], queryFn: api.bankInvestments });
}

/** Whether the owner imported from Binance, or null where there is no key for this user (034). */
export function useBinance() {
  return useQuery({
    queryKey: [...INVESTMENTS, 'binance'],
    queryFn: () =>
      api.binance().catch((error: unknown) => {
        if (error instanceof ApiError && error.status === 404) {
          return null;
        }
        throw error;
      }),
  });
}

export function useMovements(assetId: string) {
  return useQuery({ queryKey: [...INVESTMENTS, 'movements', assetId], queryFn: () => api.listMovements(assetId) });
}

export function useDaily(assetId: string) {
  return useQuery({ queryKey: [...INVESTMENTS, 'daily', assetId], queryFn: () => api.listDaily(assetId) });
}
