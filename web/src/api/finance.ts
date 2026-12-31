/**
 * Hand-written: nothing exposes an OpenAPI document. The integration tests keep these
 * shapes honest, since they declare them independently and assert against the real endpoints.
 */

import type { AuthenticatedUser } from '@/auth/useMe';
import { fileNameFrom } from '@/lib/download';

export type AccountType = 'Checking' | 'Savings' | 'CreditCard' | 'Cash' | 'Investment';

/** `Transfer` moves money between the user's own accounts: any sign, never income or expense. */
export type CategoryKind = 'Income' | 'Expense' | 'Transfer';

export interface Account {
  id: string;
  name: string;
  type: AccountType;
  currency: string;
  createdAt: string;
  /** The balance before every recorded transaction. A number for the reason `Transaction.amount` is. */
  openingBalance: number;
}

export interface Category {
  id: string;
  name: string;
  kind: CategoryKind;
  parentId: string | null;
  createdAt: string;
}

/**
 * `amount` is signed: negative leaves, positive arrives.
 *
 * It is a JavaScript number, which is a float64 — the one place in the system that
 * is not a decimal, and unavoidable in a browser (ADR-002 says as much). It is safe
 * here because the server is authoritative: every amount is rounded and stored as
 * `numeric(18,2)` there, and nothing client-side does arithmetic on money beyond
 * applying a sign. Any future totalling belongs on the API, not here.
 *
 * One exception, by design: a BRL figure shown in dollars is divided by the
 * latest USDBRL at display time, the architecture's "convert on read". That division
 * is exact, in `bigint`, and rounded once to the cent (`lib/currency.ts`).
 */
export interface Transaction {
  id: string;
  accountId: string;
  accountName: string;
  categoryId: string;
  categoryName: string;
  amount: number;
  currency: string;
  date: string;
  description: string;
  createdAt: string;
}

export interface TransactionPage {
  items: Transaction[];
  page: number;
  pageSize: number;
  total: number;
}

export interface TransactionInput {
  accountId: string;
  categoryId: string;
  amount: number;
  currency: string;
  date: string;
  description: string;
}

export interface AccountInput {
  name: string;
  type: AccountType;
  currency: string;
  /** Omitted on create means 0; omitted on update keeps the stored value. */
  openingBalance?: number;
}

/** One category's use in a range: signed, as its transactions are. */
export interface CategoryUsage {
  categoryId: string;
  count: number;
  total: number;
}

export interface CategoryInput {
  name: string;
  kind: CategoryKind;
  parentId: string | null;
}

/** Which transactions the list shows and its export (021) writes. */
export interface TransactionFilter {
  from?: string;
  to?: string;
  accountId?: string;
  categoryId?: string;
  importBatchId?: string;
}

export interface TransactionQuery extends TransactionFilter {
  page?: number;
  pageSize?: number;
}

export interface DownloadedFile {
  blob: Blob;
  fileName: string;
}

// ---- import -----------------------------------------------------------------

/** `Pluggy` is the bank connection (030): a batch no file was uploaded for. */
export type ImportSource = 'Ofx' | 'Csv' | 'Spreadsheet' | 'Pluggy';

export type ImportBatchStatus = 'Staged' | 'Committed';

export type StagedRowStatus = 'Ready' | 'Duplicate' | 'Invalid';

export type SignMode = 'Signed' | 'SignedInverted' | 'DebitCredit';

/**
 * Which rung of the cascade chose a staged row's category: `Default` is the sign
 * default, the only rows "Sugerir com IA" sends; `Ai` came from that; `User` was picked
 * by hand in the preview.
 */
export type CategorySource = 'None' | 'History' | 'Default' | 'Ai' | 'User' | 'Provider';

/** The cultures the API's amount parser knows. Case-sensitive, stored as written. */
export type AmountCulture = 'pt-BR' | 'en-US';

export interface CsvPreview {
  /** The first row of the table, header or not; the mapping step decides. */
  headers: string[];
  sampleRows: string[][];
  /** Null for a spreadsheet, which has none. */
  delimiter: string | null;
  skippedRows: number;
  rowCount: number;
}

/** The column mapping, as sent inline with an upload and as saved in a template. */
export interface CsvMappingInput {
  delimiter: string;
  hasHeader: boolean;
  culture: AmountCulture;
  dateFormat: string;
  signMode: SignMode;
  dateColumn: string;
  amountColumn: string | null;
  debitColumn: string | null;
  creditColumn: string | null;
  /** Comma-separated references, joined in order. */
  descriptionColumns: string;
}

export interface CsvTemplate extends CsvMappingInput {
  id: string;
  name: string;
  createdAt: string;
}

export interface CsvTemplateInput extends CsvMappingInput {
  name: string;
}

export interface ImportUpload {
  file: File;
  accountId: string;
  source: ImportSource;
  templateId?: string;
  mapping?: CsvMappingInput;
}

export interface ImportUploadResult {
  batchId: string;
  rowCount: number;
  ready: number;
  duplicates: number;
  invalid: number;
}

export interface ImportBatch {
  id: string;
  accountId: string;
  accountName: string;
  source: ImportSource;
  fileName: string;
  status: ImportBatchStatus;
  rowCount: number;
  committedCount: number | null;
  createdAt: string;
  committedAt: string | null;
}

/**
 * `amount` is a number for the same reason `Transaction.amount` is, and is only
 * ever displayed here, never computed with.
 */
export interface StagedRow {
  id: string;
  rowNumber: number;
  date: string | null;
  amount: number | null;
  currency: string | null;
  rawDescription: string;
  externalId: string | null;
  categoryId: string | null;
  categorySource: CategorySource;
  status: StagedRowStatus;
  included: boolean;
  issues: string[];
}

interface StagedRowCounts {
  ready: number;
  duplicates: number;
  invalid: number;
  included: number;
}

interface StagedRowPage {
  items: StagedRow[];
  page: number;
  pageSize: number;
  total: number;
}

export interface ImportBatchDetail {
  batch: ImportBatch;
  counts: StagedRowCounts;
  rows: StagedRowPage;
}

export interface StagedRowPatch {
  categoryId?: string;
  include?: boolean;
}

export interface ImportRowsQuery {
  status?: StagedRowStatus;
  page?: number;
  pageSize?: number;
}

export interface CommitResult {
  committed: number;
  skipped: number;
}

export interface UndoResult {
  deleted: number;
}

/** `suggested`: rows the AI moved off the default; `skipped`: rows sent and left as they were. */
export interface SuggestResult {
  suggested: number;
  skipped: number;
}

// ---- dashboard ----------------------------------------------------------------

/**
 * The dashboard's money is signed as stored — `expense` and every Expense category
 * `amount` are negative — and is only displayed here, never computed with, for the
 * reason `Transaction.amount` gives.
 */
export interface AccountBalance {
  accountId: string;
  name: string;
  type: AccountType;
  currency: string;
  balance: number;
  /** True for every non-BRL account: listed, but not added to `total`. */
  excludedFromTotal: boolean;
}

export interface MonthSummary {
  income: number;
  expense: number;
  net: number;
}

export interface DashboardSummary {
  balances: AccountBalance[];
  total: number;
  month: MonthSummary;
}

export interface MonthTotals {
  /** `YYYY-MM`. */
  month: string;
  income: number;
  expense: number;
}

export interface CategoryTotal {
  categoryId: string;
  name: string;
  amount: number;
  /** Fraction of the month's total for the kind, 4 places, positive. */
  share: number;
}

/**
 * What was owned at the end of a month — the summary's accounts as they stood that
 * day, plus the portfolio's value and what the linked banks hold. The current month is month-to-date.
 */
export interface NetWorthPoint {
  /** `YYYY-MM`. */
  month: string;
  accounts: number;
  investments: number;
  /** `accounts + investments`. */
  total: number;
}

/**
 * Fixed income at a linked bank (033), values net of taxes. One entry per bank, name and rate
 * (037): `deposits` CDBs, `dueDate` the first one's, `date` the oldest reading among them.
 */
export interface BankInvestment {
  id: string;
  bank: string;
  name: string;
  /** In the terms of `rateType`: 120 of `CDI` is 120% of the CDI. */
  rate: number | null;
  rateType: string | null;
  dueDate: string | null;
  invested: number | null;
  value: number;
  gain: number | null;
  date: string;
  deposits: number;
}

/** One coin of a Binance import (034): `held` is Binance's balance, `quantity` what the movements add up to. */
export interface BinanceCoinResult {
  ticker: string;
  added: number;
  quantity: number;
  held: number;
  problem: string | null;
  /** Said when `quantity` and `held` differ (037). */
  warning: string | null;
}

export interface BankInvestments {
  total: number;
  investments: BankInvestment[];
}

/** The kinds the breakdown accepts; a Transfer is neither and the API refuses it. */
export type BreakdownKind = Extract<CategoryKind, 'Income' | 'Expense'>;

// ---- market data ----------------------------------------------------------------

/** `Index` and `Currency` are compared against, never held (025). */
export type MarketAssetClass = 'StockBr' | 'Fii' | 'EtfBr' | 'Bdr' | 'StockUs' | 'Crypto' | 'Index' | 'Currency';

export type ProviderKind = 'Yahoo' | 'Brapi' | 'CoinGecko' | 'TwelveData' | 'Binance';

export type SyncTrigger = 'Scheduled' | 'Manual';

export type SyncRunStatus = 'Running' | 'Succeeded' | 'PartialFailure' | 'Failed';

/** A shared catalogue entry: every user sees and registers into the same one. */
export interface MarketAsset {
  id: string;
  ticker: string;
  name: string;
  class: MarketAssetClass;
  currency: string;
  provider: ProviderKind;
  providerSymbol: string;
  isActive: boolean;
  lastSyncedAt: string | null;
  /** Null until the whole history has been loaded from the current source (025). */
  historyLoadedAt: string | null;
  createdAt: string;
}

/** Where an entry's prices come from: what can be edited after registration (025). */
export interface MarketAssetSource {
  provider: ProviderKind;
  providerSymbol: string;
}

export interface MarketAssetInput {
  ticker: string;
  /** Omitted or blank, the API uses the ticker. */
  name?: string;
  class: MarketAssetClass;
  provider: ProviderKind;
  providerSymbol: string;
  currency: string;
}

/** An item that failed, and why; `error` is already pt-BR. */
interface SyncFailure {
  item: string;
  error: string;
}

export interface ProviderSyncSummary {
  rowsWritten: number;
  itemsSynced: number;
  itemsFailed: number;
  error: string | null;
  failures: SyncFailure[];
}

export interface SyncRun {
  id: string;
  startedAt: string;
  finishedAt: string | null;
  trigger: SyncTrigger;
  status: SyncRunStatus;
  /** Keyed by provider name: a `ProviderKind` member, or `Bcb` for the benchmark series. */
  summary: Record<string, ProviderSyncSummary>;
}

// ---- investments ----------------------------------------------------------------

export type MovementKind = 'Buy' | 'Sell' | 'Dividend' | 'Jcp' | 'Split';

/**
 * One held asset (`GET /api/investments/assets`). Figures are numbers for the reason
 * `Transaction.amount` gives, and are only displayed. The valuation, `price` through
 * `unrealisedPct`, is null until the asset has a daily row; `realisedBrl` and
 * `dividendsBrl` are null for a USD asset while no USDBRL rate exists.
 */
export interface Position {
  assetId: string;
  ticker: string;
  name: string;
  class: MarketAssetClass;
  currency: string;
  nickname: string | null;
  quantity: number;
  averageCost: number;
  price: number | null;
  priceDate: string | null;
  valueBrl: number | null;
  costBasisBrl: number | null;
  unrealisedBrl: number | null;
  unrealisedPct: number | null;
  realisedBrl: number | null;
  dividendsBrl: number | null;
}

/** `FixedIncome` is what the banks hold, which no market asset can be (037). */
export type AllocationClass = MarketAssetClass | 'FixedIncome';

/** One asset class's part of the total; `share` is a fraction, and the shares sum to 1. */
interface AllocationItem {
  class: AllocationClass;
  valueBrl: number;
  share: number;
}

/** BRL per US dollar, the latest USDBRL the market data holds, and its day. */
export interface UsdBrl {
  rate: number;
  date: string;
}

export interface PortfolioSummary {
  totalBrl: number;
  totalCostBrl: number;
  unrealisedBrl: number;
  /** The positions alone, without the banks' fixed income (037). */
  assetsTotalBrl: number;
  assetsUnrealisedBrl: number;
  /** By value, highest first; a class worth zero is left out. */
  allocation: AllocationItem[];
  /** Null while no USDBRL has been synced: nothing can be shown in dollars. */
  usdBrl: UsdBrl | null;
}

/** Either a catalogue entry already there, or a new one to register. */
export type AddAssetInput = { marketAssetId: string } | MarketAssetInput;

export interface Movement {
  id: string;
  assetId: string;
  date: string;
  kind: MovementKind;
  quantity: number;
  unitPrice: number;
  amount: number;
  fees: number;
  currency: string;
  notes: string | null;
  createdAt: string;
}

/** `currency` is omitted: the API takes the asset's. */
export interface MovementInput {
  date: string;
  kind: MovementKind;
  quantity: number;
  unitPrice: number;
  amount: number;
  fees: number;
  notes: string | null;
}

export interface DailyRow {
  date: string;
  quantity: number;
  averageCost: number;
  price: number;
  priceDate: string;
  fxRate: number;
  valueBrl: number;
  costBasisBrl: number;
}

// ---- returns --------------------------------------------------------------------

/** The `period` query value; `custom` takes `from`/`to` (`YYYY-MM-DD`). */
export type ReturnsPeriodKind = '30d' | '3m' | '6m' | 'ytd' | '12m' | '3y' | '5y' | 'inception' | 'custom';

export interface ReturnsQuery {
  period: ReturnsPeriodKind;
  from?: string;
  to?: string;
}

/** `days` runs from the base day (base 100) to `to`. */
export interface ReturnsPeriod {
  from: string;
  to: string;
  days: number;
}

/** Rates are fractions (`0.1234` is 12,34%). `annualised` is null past `decimal`'s range. */
export interface PeriodReturn {
  total: number;
  annualised: number | null;
}

export interface FxSplit {
  native: number;
  fx: number;
  total: number;
}

/**
 * One point of the base-100 chart: `date`, `portfolio`, and a key per benchmark code
 * that could anchor. A benchmark that is null in `benchmarks` has no key here.
 */
export interface ReturnsPoint {
  date: string;
  portfolio: number;
  [code: string]: number | string;
}

/**
 * `GET /api/returns/portfolio`. Everything but `benchmarks` and `series` is null when
 * nothing was held in the period. `benchmarks` is keyed by code, ordered by code.
 */
export interface Returns {
  period: ReturnsPeriod | null;
  twr: PeriodReturn | null;
  xirr: number | null;
  timingEffect: number | null;
  benchmarks: Record<string, PeriodReturn | null>;
  series: ReturnsPoint[];
  /** The banks' first reading, when their fixed income is in the figures (039); the portfolio's only. */
  fixedIncomeSince?: string | null;
}

/** `GET /api/returns/assets/{id}`: the same, and the FX split, null for a BRL asset. */
export interface AssetReturns extends Returns {
  fx: FxSplit | null;
}

// ---- compare --------------------------------------------------------------------

/** The `period` query value (026); `custom` takes `from`/`to` (`YYYY-MM-DD`). */
export type ComparePeriodKind = '1m' | '6m' | 'ytd' | '1y' | '5y' | '10y' | 'max' | 'custom';

/** Each series in its own currency, or every one converted at the day's PTAX. */
export type CompareCurrency = 'original' | 'BRL' | 'USD';

export interface CompareQuery {
  /** `asset:{marketAssetId}` or `benchmark:{code}`, in the order chosen. */
  series: string[];
  period: ComparePeriodKind;
  from?: string | undefined;
  to?: string | undefined;
  currency: CompareCurrency;
}

/**
 * One series of a comparison. `currency` is its own; it is drawn in the response's currency
 * unless that is `original`. `firstDate` is where its data begins in the currency drawn,
 * `lastDate` its last observation. Rates are fractions, null when it is not drawn.
 */
export interface CompareSeries {
  key: string;
  kind: 'asset' | 'benchmark';
  ticker: string | null;
  name: string | null;
  class: MarketAssetClass | null;
  code: string | null;
  currency: string;
  firstDate: string | null;
  lastDate: string | null;
  hasData: boolean;
  change: number | null;
  annualised: number | null;
}

/** Each series' index on `date`, base 100 on the period's `from`, in the series' order; null when not drawn. */
export interface ComparePoint {
  date: string;
  values: (number | null)[];
}

/**
 * `from` is the start, every series at 100. `startMoved`: the start is a series' first day,
 * later than the period's own start (always under Máx, which has none).
 */
export interface ComparePeriod extends ReturnsPeriod {
  startMoved: boolean;
}

/** `GET /api/compare`. `period` is null, and `points` empty, when nothing is drawn. */
export interface Comparison {
  currency: CompareCurrency;
  period: ComparePeriod | null;
  series: CompareSeries[];
  points: ComparePoint[];
}

// ---- Bank sync (030) ------------------------------------------------------------

/** An account at the bank. `readAt` is when Pluggy last read it; `accountId` the account it feeds. */
export interface BankAccount {
  externalId: string;
  bank: string;
  name: string;
  type: AccountType;
  lastDigits: string | null;
  balance: number;
  currency: string;
  readAt: string | null;
  accountId: string | null;
}

/** `problems` names the banks that did not answer. */
export interface BankAccounts {
  accounts: BankAccount[];
  problems: string[];
}

/** What a sync did for one linked account. With a `problem`, `batchId` is the batch already in review. */
export interface BankSyncResult {
  accountId: string;
  accountName: string;
  /** The file in review that held this account back; null otherwise. */
  batchId: string | null;
  added: number;
  removed: number;
  invalid: number;
  pending: number;
  /** What a card charges only on later bills; part of no balance. */
  laterInstalments: number;
  problem: string | null;
}

/** Feed an account that exists, or a new one. */
export type BankLink = { accountId: string } | { create: { name: string } };

// ---- AI ------------------------------------------------------------------------

export type AnalysisStatus = 'Pending' | 'Running' | 'Completed' | 'Failed';

/**
 * One month's analysis. `content` is the provider's markdown, only when `Completed`, and
 * untrusted: render it with `Markdown`, never as HTML. `error` is pt-BR, only when `Failed`.
 */
export interface AiAnalysis {
  id: string;
  month: string;
  status: AnalysisStatus;
  content: string | null;
  error: string | null;
  promptVersion: string;
  createdAt: string;
  startedAt: string | null;
  completedAt: string | null;
}

/** The month's AI spend against the cap. `spentBrl` has up to 4 places; display only. */
export interface AiUsage {
  month: string;
  spentBrl: number;
  budgetBrl: number;
  calls: number;
}

/**
 * A refusal from the API, with the offending fields a 400 names and, for the 409 an
 * upload gets while another import is open, the id of that import.
 */
export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
    readonly fields: Record<string, string[]> = {},
    readonly openBatchId: string | null = null,
  ) {
    super(message);
    this.name = 'ApiError';
  }
}

async function request<T>(url: string, init?: RequestInit): Promise<T> {
  // A FormData body sets its own multipart boundary; only a JSON string needs the
  // header, and forcing it onto multipart would break the upload.
  const response = await send(url, {
    ...init,
    credentials: 'same-origin',
    headers: typeof init?.body === 'string' ? { 'Content-Type': 'application/json' } : {},
  });

  if (response.ok) {
    return response.status === 204 ? (undefined as T) : ((await response.json()) as T);
  }

  throw await refusal(response);
}

/**
 * A file the API sends (021): the whole body, and the name its `Content-Disposition`
 * gives. A refusal is an `ApiError`, as for any other request.
 */
async function download(url: string, fallbackName: string): Promise<DownloadedFile> {
  const response = await send(url, { credentials: 'same-origin' });

  if (!response.ok) {
    throw await refusal(response);
  }

  return {
    blob: await response.blob(),
    fileName: fileNameFrom(response.headers.get('Content-Disposition'), fallbackName),
  };
}

/**
 * The fetch every call makes. A request that gets no answer at all is not an `ApiError`, so
 * nothing takes it for a refusal, but its message is a sentence: the browser's own is English
 * and differs from one browser to the next.
 */
async function send(url: string, init: RequestInit): Promise<Response> {
  try {
    return await fetch(url, init);
  } catch (error) {
    throw new Error('Não foi possível falar com o servidor. Confira a conexão e tente de novo.', { cause: error });
  }
}

async function refusal(response: Response): Promise<ApiError> {
  // Every refusal the API writes is problem details with a pt-BR `detail`, but a 400, whose
  // `errors` hold pt-BR messages under ASP.NET's English `title`. The rest come with no body:
  // a 401, a 404 for a row that is gone, the Origin check's 403, a server that failed.
  const problem = await response.json().catch(() => ({}) as Record<string, unknown>);
  const fields = (problem.errors as Record<string, string[]> | undefined) ?? {};

  return new ApiError(
    response.status,
    (problem.detail as string | undefined) ?? (Object.values(fields).flat().join(' ') || statusSentence(response.status)),
    fields,
    typeof problem.openBatchId === 'string' ? problem.openBatchId : null,
  );
}

/** What a refusal says when it brings no sentence of its own. */
function statusSentence(status: number): string {
  if (status === 401) {
    return 'Sua sessão terminou. Entre de novo para continuar.';
  }

  if (status === 404) {
    return 'Este item não existe mais; talvez tenha sido excluído em outra aba. Recarregue a página.';
  }

  return status >= 500
    ? 'O servidor não conseguiu concluir a operação. Tente de novo em instantes.'
    : `Não foi possível concluir a operação (erro ${status}).`;
}

function searchParams(query: object): string {
  const search = new URLSearchParams();

  for (const [key, value] of Object.entries(query)) {
    if (value !== undefined && value !== '') {
      search.set(key, String(value));
    }
  }

  return search.toString();
}

function uploadBody(upload: ImportUpload): FormData {
  const body = new FormData();

  body.append('file', upload.file, upload.file.name);
  body.append('accountId', upload.accountId);
  body.append('source', upload.source);

  if (upload.templateId) {
    body.append('templateId', upload.templateId);
  }

  for (const [key, value] of Object.entries(upload.mapping ?? {})) {
    if (value !== null && value !== undefined) {
      body.append(key, String(value));
    }
  }

  return body;
}

export const api = {
  listAccounts: () => request<Account[]>('/api/accounts'),

  createAccount: (input: AccountInput) =>
    request<Account>('/api/accounts', { method: 'POST', body: JSON.stringify(input) }),

  updateAccount: (id: string, input: AccountInput) =>
    request<Account>(`/api/accounts/${id}`, { method: 'PUT', body: JSON.stringify(input) }),

  deleteAccount: (id: string) => request<void>(`/api/accounts/${id}`, { method: 'DELETE' }),

  /** 404 to everyone but the owner of a configured bank connection. */
  listBankAccounts: () => request<BankAccounts>('/api/bank-sync/accounts'),

  linkBankAccount: (externalId: string, link: BankLink) =>
    request<void>(`/api/bank-sync/accounts/${encodeURIComponent(externalId)}/link`, {
      method: 'PUT',
      body: JSON.stringify(link),
    }),

  syncBanks: () => request<BankSyncResult[]>('/api/bank-sync', { method: 'POST' }),

  listCategories: () => request<Category[]>('/api/categories'),

  createCategory: (input: CategoryInput) =>
    request<Category>('/api/categories', { method: 'POST', body: JSON.stringify(input) }),

  updateCategory: (id: string, input: CategoryInput) =>
    request<Category>(`/api/categories/${id}`, { method: 'PUT', body: JSON.stringify(input) }),

  deleteCategory: (id: string) => request<void>(`/api/categories/${id}`, { method: 'DELETE' }),

  /** The 12 months ending today unless a range is given. */
  categoryUsage: () => request<CategoryUsage[]>('/api/categories/usage'),

  listTransactions: (query: TransactionQuery) =>
    request<TransactionPage>(`/api/transactions?${searchParams(query)}`),

  /** Every transaction `filter` selects, not one page, as the CSV the API writes (021). */
  exportTransactions: (filter: TransactionFilter) =>
    download(`/api/transactions/export?${searchParams(filter)}`, 'lancamentos.csv'),

  createTransaction: (input: TransactionInput) =>
    request<Transaction>('/api/transactions', { method: 'POST', body: JSON.stringify(input) }),

  updateTransaction: (id: string, input: TransactionInput) =>
    request<Transaction>(`/api/transactions/${id}`, { method: 'PUT', body: JSON.stringify(input) }),

  deleteTransaction: (id: string) =>
    request<void>(`/api/transactions/${id}`, { method: 'DELETE' }),

  /**
   * A CSV's or a spreadsheet's first rows. `culture` and `dateFormat` only matter to a
   * spreadsheet, whose typed cells the API writes in them.
   */
  previewCsv: (
    file: File,
    options: { delimiter?: string | undefined; culture?: string | undefined; dateFormat?: string | undefined } = {},
  ) => {
    const body = new FormData();
    body.append('file', file, file.name);

    for (const [name, value] of Object.entries(options)) {
      if (value) {
        body.append(name, value);
      }
    }

    return request<CsvPreview>('/api/imports/preview-csv', { method: 'POST', body });
  },

  uploadImport: (upload: ImportUpload) =>
    request<ImportUploadResult>('/api/imports', { method: 'POST', body: uploadBody(upload) }),

  listImports: () => request<ImportBatch[]>('/api/imports'),

  getImport: (id: string, query: ImportRowsQuery = {}) =>
    request<ImportBatchDetail>(`/api/imports/${id}?${searchParams(query)}`),

  patchImportRow: (batchId: string, rowId: string, patch: StagedRowPatch) =>
    request<StagedRow>(`/api/imports/${batchId}/rows/${rowId}`, {
      method: 'PATCH',
      body: JSON.stringify(patch),
    }),

  commitImport: (id: string) =>
    request<CommitResult>(`/api/imports/${id}/commit`, { method: 'POST' }),

  discardImport: (id: string) => request<void>(`/api/imports/${id}`, { method: 'DELETE' }),

  undoImport: (id: string) => request<UndoResult>(`/api/imports/${id}/undo`, { method: 'POST' }),

  suggestCategories: (id: string) =>
    request<SuggestResult>(`/api/imports/${id}/suggest`, { method: 'POST' }),

  /** Answers the whole of `GET /api/auth/me`, so the caller can put it straight in the cache. */
  updateMe: (input: { aiEnabled: boolean }) =>
    request<AuthenticatedUser>('/api/auth/me', { method: 'PATCH', body: JSON.stringify(input) }),

  /** 023: the account and everything in it, for good. The answer also ends the session. */
  deleteMe: () => request<void>('/api/auth/me', { method: 'DELETE' }),

  requestAnalysis: (month: string) =>
    request<{ analysisId: string }>('/api/ai/analyses', { method: 'POST', body: JSON.stringify({ month }) }),

  listAnalyses: (month: string) => request<AiAnalysis[]>(`/api/ai/analyses?${searchParams({ month })}`),

  aiUsage: () => request<AiUsage>('/api/ai/usage'),

  dashboardSummary: (month: string) =>
    request<DashboardSummary>(`/api/dashboard/summary?${searchParams({ month })}`),

  dashboardMonthly: (months: number) =>
    request<MonthTotals[]>(`/api/dashboard/monthly?${searchParams({ months })}`),

  dashboardNetWorth: (months: number) =>
    request<NetWorthPoint[]>(`/api/dashboard/net-worth?${searchParams({ months })}`),

  dashboardByCategory: (month: string, kind: BreakdownKind) =>
    request<CategoryTotal[]>(`/api/dashboard/by-category?${searchParams({ month, kind })}`),

  searchMarketAssets: (q: string) => request<MarketAsset[]>(`/api/market-data/assets?${searchParams({ q })}`),

  registerMarketAsset: (input: MarketAssetInput) =>
    request<MarketAsset>('/api/market-data/assets', { method: 'POST', body: JSON.stringify(input) }),

  updateMarketAssetSource: (id: string, source: MarketAssetSource) =>
    request<MarketAsset>(`/api/market-data/assets/${id}`, { method: 'PATCH', body: JSON.stringify(source) }),

  listSyncRuns: () => request<SyncRun[]>('/api/market-data/sync-runs'),

  triggerSync: () =>
    request<{ syncRunId: string }>('/api/market-data/sync', { method: 'POST', body: JSON.stringify({}) }),

  listPositions: () => request<Position[]>('/api/investments/assets'),

  portfolioSummary: () => request<PortfolioSummary>('/api/investments/summary'),

  bankInvestments: () => request<BankInvestments>('/api/investments/bank'),

  /** 404 to everyone but the owner of a configured key (034). `problems` are the last run's (037). */
  binance: () => request<{ imported: boolean; problems: string[] }>('/api/investments/binance'),

  importBinance: () => request<BinanceCoinResult[]>('/api/investments/binance', { method: 'POST' }),

  addAsset: (input: AddAssetInput) =>
    request<Position>('/api/investments/assets', { method: 'POST', body: JSON.stringify(input) }),

  removeAsset: (id: string) => request<void>(`/api/investments/assets/${id}`, { method: 'DELETE' }),

  listMovements: (assetId: string) => request<Movement[]>(`/api/investments/assets/${assetId}/movements`),

  createMovement: (assetId: string, input: MovementInput) =>
    request<Movement>(`/api/investments/assets/${assetId}/movements`, { method: 'POST', body: JSON.stringify(input) }),

  updateMovement: (id: string, input: MovementInput) =>
    request<Movement>(`/api/investments/movements/${id}`, { method: 'PUT', body: JSON.stringify(input) }),

  deleteMovement: (id: string) => request<void>(`/api/investments/movements/${id}`, { method: 'DELETE' }),

  listDaily: (assetId: string) => request<DailyRow[]>(`/api/investments/assets/${assetId}/daily`),

  portfolioReturns: (query: ReturnsQuery) => request<Returns>(`/api/returns/portfolio?${searchParams(query)}`),

  assetReturns: (assetId: string, query: ReturnsQuery) =>
    request<AssetReturns>(`/api/returns/assets/${assetId}?${searchParams(query)}`),

  compare: ({ series, currency, ...period }: CompareQuery) =>
    request<Comparison>(
      `/api/compare?${searchParams({ series: series.join(','), ...period, currency: currency === 'original' ? undefined : currency })}`,
    ),

  listCsvTemplates: () => request<CsvTemplate[]>('/api/csv-templates'),

  createCsvTemplate: (input: CsvTemplateInput) =>
    request<CsvTemplate>('/api/csv-templates', { method: 'POST', body: JSON.stringify(input) }),
};
