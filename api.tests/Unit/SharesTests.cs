using Finance.Api.Application.Dashboard;

namespace Finance.Api.Tests.Unit;

public sealed class SharesTests
{
    /// <summary>040 spec test 5: more refunded than spent.</summary>
    [Fact]
    public void A_category_on_the_other_side_of_zero_has_no_share()
    {
        Assert.Equal([0.75m, 0.25m, 0m], Shares.Of([-30m, -10m, 20m]));
        Assert.Equal([0m, 1m], Shares.Of([-1m, 5m]));
    }
}
