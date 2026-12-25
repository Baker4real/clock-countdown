using System.Text;
using MinminCountdown.Core;

namespace MinminCountdown.Verification;

internal static partial class VerificationSuite
{
    private static void VerifyDeploymentEquivalenceUnchanged()
    {
        var settings = Encoding.UTF8.GetBytes(SettingsFixtures.VersionEleven);
        var result = SettingsDeploymentEquivalence.Evaluate(
            settings,
            settings,
            new DateTimeOffset(2031, 9, 10, 2, 16, 0, TimeSpan.Zero));

        Equal(true, result.Equivalent, "未变化设置等价");
        Equal("unchanged", result.ReasonCategory, "未变化设置原因类别");
    }

    private static void VerifyDeploymentEquivalenceVersion(DeploymentVersionFixture fixture)
    {
        var result = SettingsDeploymentEquivalence.Evaluate(
            Encoding.UTF8.GetBytes(fixture.BeforeJson),
            Encoding.UTF8.GetBytes(fixture.AfterJson),
            DeploymentEquivalenceFixtures.MigrationUtc);
        Equal(fixture.ExpectedEquivalent, result.Equivalent, $"v{fixture.Version} 部署等价结论");
        Equal(fixture.ExpectedReason, result.ReasonCategory, $"v{fixture.Version} 原因类别");
    }

    private static void VerifyDeploymentEquivalenceMutation(DeploymentMutationFixture fixture)
    {
        var before = DeploymentEquivalenceFixtures.BeforeJson(fixture.Version);
        var after = DeploymentEquivalenceFixtures.MutateAfter(
            DeploymentEquivalenceFixtures.AfterJson(fixture.Version),
            fixture.Mutation);
        var result = SettingsDeploymentEquivalence.Evaluate(
            Encoding.UTF8.GetBytes(before),
            Encoding.UTF8.GetBytes(after),
            DeploymentEquivalenceFixtures.MigrationUtc);

        Equal(fixture.ExpectedEquivalent, result.Equivalent, $"{fixture.Name} 等价结论");
        Equal(fixture.ExpectedReason, result.ReasonCategory, $"{fixture.Name} 原因类别");
    }
}
