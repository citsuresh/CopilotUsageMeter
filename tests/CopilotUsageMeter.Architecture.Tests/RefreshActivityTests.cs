using System.Runtime.Serialization.Json;
using CopilotUsageMeter.Contracts;
using CopilotUsageMeter.Core;

namespace CopilotUsageMeter.Architecture.Tests;

public sealed class RefreshActivityTests
{
    private static readonly TimeSpan Minimum = TimeSpan.FromMilliseconds(500);

    [Fact]
    public void ShortReadsNeverCountAsRefreshing()
    {
        var now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var activity = new RefreshActivity(Minimum, () => now);
        Assert.True(activity.Set("local", true));
        now += TimeSpan.FromMilliseconds(499);
        Assert.False(activity.IsRefreshing);
        activity.Set("local", false);
        now += TimeSpan.FromSeconds(5);
        Assert.False(activity.IsRefreshing);
    }

    [Fact]
    public void LongReadsCountUntilTheyFinishAndRepeatedStartsKeepTheOriginalTime()
    {
        var now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var activity = new RefreshActivity(Minimum, () => now);
        Assert.True(activity.Set("account", true));
        now += TimeSpan.FromMilliseconds(300);
        Assert.False(activity.Set("account", true));
        now += TimeSpan.FromMilliseconds(200);
        Assert.True(activity.IsRefreshing);
        activity.Set("account", false);
        Assert.False(activity.IsRefreshing);
    }

    [Fact]
    public void AnyVisibleSourceKeepsTheIndicatorOn()
    {
        var now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");
        var activity = new RefreshActivity(Minimum, () => now);
        activity.Set("local", true);
        now += TimeSpan.FromSeconds(1);
        activity.Set("account", true);
        Assert.True(activity.IsRefreshing);
        activity.Set("local", false);
        Assert.False(activity.IsRefreshing);
        now += TimeSpan.FromSeconds(1);
        Assert.True(activity.IsRefreshing);
    }

    [Fact]
    public void StateProjectsTheRefreshingFlagAndReportsOnlyRealTransitions()
    {
        var state = new TrackingUsageState("host-001");
        Assert.False(state.GetSnapshot().IsRefreshing);
        var revision = state.GetSnapshot().Revision;
        Assert.True(state.SetRefreshing(true));
        Assert.True(state.GetSnapshot().IsRefreshing);
        Assert.True(state.GetSnapshot().Revision > revision);
        Assert.False(state.SetRefreshing(true));
        Assert.True(state.SetRefreshing(false));
        Assert.False(state.GetSnapshot().IsRefreshing);
    }

    [Fact]
    public void AccountActivityClearsWhileLocalActivityContinues()
    {
        var now = DateTimeOffset.UnixEpoch;
        var activity = new RefreshActivity(Minimum, () => now);
        activity.Set("local", true);
        now += Minimum;
        Assert.True(activity.IsRefreshing);
        Assert.False(activity.IsSourceRefreshing("account"));
        activity.Set("account", true);
        now += TimeSpan.FromMilliseconds(499);
        Assert.False(activity.IsSourceRefreshing("account"));
        Assert.False(activity.Set("account", true));
        now += TimeSpan.FromMilliseconds(1);
        Assert.True(activity.IsSourceRefreshing("account"));
        activity.Set("account", false);
        Assert.False(activity.IsSourceRefreshing("account"));
        Assert.True(activity.IsRefreshing);
        activity.Set("account", true);
        Assert.False(activity.IsSourceRefreshing("account"));
        activity.Set("local", false);
        Assert.False(activity.IsRefreshing);
    }

    [Fact]
    public void AccountTransitionsPublishEvenWhileTheGlobalFlagStaysOn()
    {
        var state = new TrackingUsageState("host-001");
        Assert.True(state.SetRefreshing(true));
        var localOnly = state.ProjectContext(null, "chat-001", null);
        Assert.False(localOnly.IsAccountRefreshing);
        Assert.True(state.SetRefreshing(true, true));
        var account = state.ProjectContext(null, "chat-002", null);
        Assert.True(account.IsRefreshing);
        Assert.True(account.IsAccountRefreshing);
        Assert.Equal(localOnly.Revision + 1, account.Revision);
        Assert.False(state.SetRefreshing(true, true));
        Assert.True(state.SetRefreshing(true, false));
        var finishedAccount = state.GetSnapshot();
        Assert.True(finishedAccount.IsRefreshing);
        Assert.False(finishedAccount.IsAccountRefreshing);
        Assert.Equal(account.Revision + 1, finishedAccount.Revision);
        Assert.True(state.SetRefreshing(false));
        Assert.False(state.GetSnapshot().IsRefreshing);
        Assert.False(state.GetSnapshot().IsAccountRefreshing);
    }

    [Fact]
    public void RefreshingFlagSurvivesSerializationAndOlderPayloadsDefaultToFalse()
    {
        var serializer = new DataContractJsonSerializer(typeof(UsageSnapshot));
        using var stream = new MemoryStream();
        serializer.WriteObject(stream, new UsageSnapshot { IsRefreshing = true, IsAccountRefreshing = true });
        stream.Position = 0;
        var snapshot = (UsageSnapshot)serializer.ReadObject(stream)!;
        Assert.True(snapshot.IsRefreshing);
        Assert.True(snapshot.IsAccountRefreshing);

        using var older = new MemoryStream("{\"Revision\":3,\"IsRefreshing\":true}"u8.ToArray());
        var legacy = (UsageSnapshot)serializer.ReadObject(older)!;
        Assert.True(legacy.IsRefreshing);
        Assert.False(legacy.IsAccountRefreshing);
        using var oldest = new MemoryStream("{\"Revision\":3}"u8.ToArray());
        Assert.False(((UsageSnapshot)serializer.ReadObject(oldest)!).IsRefreshing);
    }
}
