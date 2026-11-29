namespace Portfolio.Tests.Build;

/// <summary>
/// CI runs the suite twice (.github/actions/build-and-test): with culture data, as the API
/// runs, and without it, as the browser runs the client with InvariantGlobalization.
/// Portfolio.Shared runs in both, and code there that depends on culture data makes the two
/// disagree with no error (#122). This checks each run is in the mode it says it is, so the
/// second cannot quietly repeat the first.
/// </summary>
public class GlobalizationModeTests
{
    [Fact]
    public void Run_IsInTheGlobalizationModeItExpects()
    {
        // Set by CI for each run. A local run sets nothing and may be in either mode.
        var expected = Environment.GetEnvironmentVariable("PORTFOLIO_EXPECT_INVARIANT");
        if (expected is null)
        {
            return;
        }

        Assert.Equal(expected == "1", IsInvariant());
    }

    /// <summary>
    /// Measured by the behaviour the rule exists for: without culture data, Normalize
    /// returns the text unchanged (CLAUDE.md), so an e with a separate acute accent stays
    /// two characters instead of becoming é.
    /// </summary>
    private static bool IsInvariant()
    {
        var decomposed = "e" + (char)0x0301;
        return decomposed.Normalize().Length == 2;
    }
}
