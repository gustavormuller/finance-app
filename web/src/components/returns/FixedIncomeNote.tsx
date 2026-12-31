import { formatDate } from '@/lib/labels';

/** 039: the banks' fixed income is in the return, but not what left before it was first read. */
export default function FixedIncomeNote({ since }: { since: string }) {
  return (
    <p className="text-muted-foreground text-sm">
      Inclui a renda fixa que você tem hoje nos bancos. O que foi resgatado antes de {formatDate(since)} não aparece, porque o banco não
      informa.
    </p>
  );
}
