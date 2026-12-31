using System.Collections.Concurrent;
using System.Globalization;
using Finance.Api.Domain.Import;
using Finance.Api.Infrastructure.Binance;

namespace Finance.Api.Application.Investments;

/// <summary>
/// 037: what each user's last Binance run has to say, for the card on Investimentos. In memory:
/// the run at the start of the app writes it again (decision 7).
/// </summary>
public sealed class BinanceProblems
{
    private readonly ConcurrentDictionary<Guid, IReadOnlyList<string>> _last = new();

    public IReadOnlyList<string> Of(Guid userId) => _last.GetValueOrDefault(userId) ?? [];

    public void Record(Guid userId, IReadOnlyList<string> problems) => _last[userId] = problems;

    /// <summary>Why a run gave nothing, in words for the screen.</summary>
    public static string Sentence(BinanceFailure? failure) => failure switch
    {
        BinanceFailure.KeyRefused =>
            "A Binance recusou a chave de acesso. Crie uma nova, só de leitura, e atualize a configuração do aplicativo.",
        BinanceFailure.KeyTooStrong =>
            "A chave da Binance permite mais do que leitura, e por isso não foi usada. Deixe só a permissão de leitura.",
        _ => "Não foi possível falar com a Binance agora. Tente de novo em alguns minutos.",
    };

    /// <summary>Coins that came or went in another way (034, decision 6).</summary>
    public static string Difference(decimal held, decimal quantity)
    {
        static string Amount(decimal value) => value.ToString("#,##0.########", AmountParser.NumberFormat("pt-BR"));

        return $"A Binance mostra {Amount(held)} e as compras e vendas somam {Amount(quantity)}. " +
            "Depósitos, saques e Earn não são importados.";
    }
}
