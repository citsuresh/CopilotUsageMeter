using CopilotUsageMeter.Contracts;
using CopilotUsageMeter.Panel.Core;

namespace CopilotUsageMeter.Architecture.Tests;

public sealed class UsageDisplayTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 12, 16, 51, 0, TimeSpan.Zero);

    private static UsageSnapshot Snapshot(decimal consumed = 6339, decimal allowance = 100000, int turns = 3, DateTimeOffset? asOf = null) => new()
    {
        HostInstanceId = "0123456789abcdef", Revision = 7, RefreshCount = 3, IsDemo = false,
        Account = new AccountUsage
        {
            Status = "available", Unit = "github-premium-interactions", Allowance = allowance, Consumed = consumed, Remaining = allowance - consumed,
            AsOfUtc = asOf ?? Now.AddMinutes(-5), NextRefreshUtc = Now.AddMinutes(10), ResetUtc = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero),
            Login = "octo", Source = "GitHub"
        },
        Local = new LocalUsage
        {
            Status = "available", OverallCredits = 2688, RepositoryCredits = 1378, InputTokens = 1234567, OutputTokens = 4321,
            AsOfUtc = Now, WindowStartUtc = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero),
            CurrentChat = new CurrentChatUsage
            {
                Status = "available", AsOfUtc = Now, TotalCredits = 58,
                Turns = Enumerable.Range(0, turns).Select(i => new CurrentChatTurnUsage { TurnIndex = i, Credits = i + 1, TimestampUtc = Now.AddMinutes(-i) }).ToArray()
            }
        }
    };

    private static UsageDisplay Create(UsageSnapshot? snapshot, bool connected = true) => UsageDisplay.Create(snapshot, connected, Now, TimeZoneInfo.Utc);

    [Theory]
    [InlineData(6339, GitHubLevel.Normal)]
    [InlineData(84999, GitHubLevel.Normal)]
    [InlineData(85000, GitHubLevel.Warning)]
    [InlineData(99999, GitHubLevel.Warning)]
    [InlineData(100000, GitHubLevel.Over)]
    [InlineData(112000, GitHubLevel.Over)]
    public void ClassifiesAllowanceUse(int consumed, GitHubLevel level)
    {
        var display = Create(Snapshot(consumed));
        Assert.Equal(level, display.Level);
        Assert.InRange(display.UsedFraction!.Value, 0, 1);
    }

    [Theory]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(999.5, "999.5")]
    [InlineData(1000, "1K")]
    [InlineData(1049, "1K")]
    [InlineData(1050, "1.1K")]
    [InlineData(17840, "17.8K")]
    [InlineData(100000, "100K")]
    [InlineData(999949, "999.9K")]
    [InlineData(999950, "1M")]
    [InlineData(1234567, "1.2M")]
    [InlineData(-17840, "-17.8K")]
    public void CompactShortensLargeFigures(double value, string expected) =>
        Assert.Equal(expected, UsageDisplay.Compact((decimal)value));

    [Fact]
    public void CompactHeadlineFallsBackToTheFullTextWithoutFigures()
    {
        var display = Create(Snapshot(consumed: 17840));
        Assert.Equal("17,840 / 100K", display.GitHubCompactHeadline);
        Assert.Equal("Not signed in", Create(new UsageSnapshot { Account = new AccountUsage { Status = "signed-out" } }).GitHubCompactHeadline);
    }

    [Fact]
    public void CompactHeadlineKeepsUsageExactAndAbbreviatesOnlyTheAllowance()
    {
        var display = Create(Snapshot(consumed: 17930));
        Assert.Equal("17,930 / 100K", display.GitHubCompactHeadline);
        Assert.Equal("17,930 / 100,000", display.GitHubHeadline);
        Assert.Equal("17,930 of 100,000 (17.9%)", display.GitHubSummary);
    }

    [Fact]
    public void LiveSessionCostWinsWithoutChangingRecordedOrAccountAccounting()
    {
        var display = Create(Snapshot());
        display.ApplySessionCost(62.5d, activeChatKnown: true);
        Assert.Equal("Session cost (Visual Studio): 62.5 credits", display.SessionCostText);
        Assert.Equal("Session cost 62.5", display.SessionCostCompactText);
        Assert.True(display.HasSessionCost);
        Assert.Contains("not added to either", display.SessionCostNote);
        Assert.Equal("Session cost 62.5", display.ChatText);
        Assert.Equal("$0.625 estd.", display.CurrentChatCostText);
        Assert.Contains("Session cost 62.5", display.AccessibleSummary);
        Assert.Equal("2,688 total", display.LocalTotalText);
        Assert.Equal("$63.39", display.GitHubCostText);
        Assert.Equal(58m, display.Segments.Single(segment => segment.Kind == LocalSegmentKind.Chat).Credits);
        Assert.Equal(3, display.Bars.Length);
        display.ApplySessionCost(63d, activeChatKnown: true);
        Assert.Equal("Session cost 63", display.SessionCostCompactText);
    }

    [Fact]
    public void LiveTotalBelowRecordedHistoryIsPartialAndUsesTheRecordedChat()
    {
        var display = Create(Snapshot());
        display.ApplySessionCost(5d, activeChatKnown: true, new[] { 5d });
        Assert.Equal("Session cost (recorded history fallback): 58 credits", display.SessionCostText);
        Assert.Contains("only responses received in this instance", display.SessionCostNote);
        Assert.Equal("This chat 58", display.ChatText);
        Assert.Equal(3, display.Bars.Length);
        Assert.DoesNotContain(display.Bars, bar => bar.Tooltip.StartsWith("Response "));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(-1d)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void MissingOrInvalidLiveCostFallsBackExplicitlyToRecordedWholeChat(double? live)
    {
        var display = Create(Snapshot());
        display.ApplySessionCost(live, activeChatKnown: true);
        Assert.Equal("Session cost (recorded history fallback): 58 credits", display.SessionCostText);
        Assert.True(display.HasSessionCost);
        Assert.Contains("may lag", display.SessionCostNote);
    }

    [Fact]
    public void SessionCostUnavailableDoesNotUseAnotherChatOrMonthlyTotals()
    {
        var snapshot = Snapshot();
        var display = Create(snapshot);
        display.ApplySessionCost(42.5d, activeChatKnown: false);
        Assert.Equal("Session cost: unavailable", display.SessionCostText);
        Assert.False(display.HasSessionCost);
        snapshot.Local.CurrentChat.Status = "history_command_failed";
        display = Create(snapshot);
        display.ApplySessionCost(null, activeChatKnown: true);
        Assert.False(display.HasSessionCost);
        Assert.Equal("Chat unavailable", display.SessionCostCompactText);
        display.ApplySessionCost(0d, activeChatKnown: true);
        Assert.Equal("Chat unavailable", display.SessionCostCompactText);
        Assert.False(display.HasSessionCost);
        Assert.DoesNotContain("This chat 0", display.AccessibleSummary);
        display.ApplySessionCost(0d, activeChatKnown: true, new[] { 0d });
        Assert.Equal("Session cost 0", display.SessionCostCompactText);
        Assert.Equal("Session cost 0", display.ChatText);
    }

    [Fact]
    public void LiveResponsesDrawTheUsualBarsWhenRecordedHistoryIsMissing()
    {
        var snapshot = Snapshot();
        snapshot.Local.CurrentChat.Status = "not_found";
        var display = Create(snapshot);
        Assert.False(display.HasChat);
        display.ApplySessionCost(11.7d, activeChatKnown: true, new[] { 5.9d, double.NaN, 5.8d });
        Assert.True(display.HasChat);
        Assert.Equal("Session cost 11.7", display.ChatText);
        Assert.Equal("LAST 2 RESPONSES", display.BarsCaption);
        Assert.Equal(new[] { 1d, 5.8 / 5.9 }, display.Bars.Select(bar => bar.Fraction), new ToleranceComparer());
        Assert.True(display.Bars[1].IsNewest);
        Assert.StartsWith("Response 2: 5.8 credits", display.Bars[1].Tooltip);
        Assert.Equal("last 5.8", display.LastText);
        Assert.Equal("2,688 total", display.LocalTotalText);
        Assert.DoesNotContain(display.Segments, segment => segment.Kind == LocalSegmentKind.Chat);
    }

    [Fact]
    public void FirstLiveResponseShowsAnInProgressBarAndKeepsItsCompletedBarVisible()
    {
        var snapshot = Snapshot();
        snapshot.Local.CurrentChat.Status = "not_found";
        snapshot.Local.CurrentChat.TotalCredits = null;
        snapshot.Local.CurrentChat.Turns = Array.Empty<CurrentChatTurnUsage>();
        var display = Create(snapshot);

        display.ApplySessionCost(0.75d, activeChatKnown: true, Array.Empty<double>(), responseInProgress: true);

        var pending = Assert.Single(display.Bars);
        Assert.True(pending.IsInProgress);
        Assert.Contains("Response 1 (in progress)", pending.Tooltip);
        Assert.Equal("CURRENT RESPONSE", display.BarsCaption);
        Assert.Equal("0.8", display.LastText);
        Assert.Contains("response in progress 0.8 credits", display.AccessibleSummary);
        Assert.Equal(1, UsageDisplay.BarCountFor(12, display.Bars.Length, allowFewerThanMinimum: true));

        display.ApplySessionCost(1.25d, activeChatKnown: true, new[] { 1.25d });

        var completed = Assert.Single(display.Bars);
        Assert.False(completed.IsInProgress);
        Assert.StartsWith("Response 1:", completed.Tooltip);
        Assert.Equal("LAST 1 RESPONSE", display.BarsCaption);
        Assert.Equal("last 1.3", display.LastText);
        Assert.Equal(1, UsageDisplay.BarCountFor(12, display.Bars.Length, allowFewerThanMinimum: true));
    }

    [Fact]
    public void InProgressBarUsesOnlyTheLiveSessionDeltaAndRequiresAPendingResponse()
    {
        var snapshot = Snapshot();
        snapshot.Local.CurrentChat.Status = "not_found";
        snapshot.Local.CurrentChat.TotalCredits = null;
        var display = Create(snapshot);

        display.ApplySessionCost(14.25d, activeChatKnown: true, new[] { 5.5d, 6.25d }, responseInProgress: true);

        Assert.Equal(3, display.Bars.Length);
        Assert.False(display.Bars[0].IsInProgress);
        Assert.True(display.Bars[^1].IsInProgress);
        Assert.Contains("Response 3 (in progress): 2.5 credits", display.Bars[^1].Tooltip);
        Assert.Equal("2.5", display.LastText);

        display.ApplySessionCost(14.25d, activeChatKnown: true, new[] { 5.5d, 6.25d });

        Assert.DoesNotContain(display.Bars, bar => bar.IsInProgress);
    }

    [Fact]
    public void LiveSessionCreditsIsSetOnlyWhenTheChatLabelShowsTheLiveTotal()
    {
        var snapshot = Snapshot();
        snapshot.Local.CurrentChat.Status = "not_found";
        snapshot.Local.CurrentChat.TotalCredits = null;
        var display = Create(snapshot);
        display.ApplySessionCost(7.5d, activeChatKnown: true, new[] { 7.5d });
        Assert.Equal(7.5m, display.LiveSessionCredits);

        display.ApplySessionCost(null, activeChatKnown: true, new[] { 3d });
        Assert.Null(display.LiveSessionCredits);
    }

    [Fact]
    public void InProgressBarCountsOnlyCostAddedSinceTheResponseStartedEvenWhenFootersMissSomeCost()
    {
        var snapshot = Snapshot();
        snapshot.Local.CurrentChat.Status = "not_found";
        snapshot.Local.CurrentChat.TotalCredits = null;
        var display = Create(snapshot);

        // Completed footers sum to 12.0, but the session cost was already 13.1 before this reply began.
        display.ApplySessionCost(13.6d, activeChatKnown: true, new[] { 5.5d, 6.5d }, responseInProgress: true, sessionCostBeforeResponse: 13.1d);

        Assert.True(display.Bars[^1].IsInProgress);
        Assert.Equal("0.5", display.LastText);
    }

    [Fact]
    public void LiveResponsesNeverBecomeTheWholeChatTotalAndAreCappedToTheNewest()
    {
        var display = Create(Snapshot());
        display.ApplySessionCost(null, activeChatKnown: true, Enumerable.Range(1, 25).Select(i => (double)i).ToArray());
        Assert.Equal("This chat 58", display.ChatText);
        Assert.Equal(UsageDisplay.MaximumBars, display.Bars.Length);
        Assert.Equal(5, display.Bars[0].TurnIndex);
        Assert.StartsWith("Response 25: 25 credits", display.Bars[^1].Tooltip);
        var unknown = Create(Snapshot());
        unknown.ApplySessionCost(9d, activeChatKnown: false, new[] { 9d });
        Assert.Equal("This chat 58", unknown.ChatText);
        Assert.Equal("LAST 3 TURNS", unknown.BarsCaption);
    }

    private sealed class ToleranceComparer : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) < 1e-9;
        public int GetHashCode(double obj) => 0;
    }

    [Fact]
    public void SessionCostFallbackRejectsOfflineSnapshotsAndRecentTurnOnlyTotals()
    {
        var snapshot = Snapshot();
        var offline = Create(snapshot, connected: false);
        offline.ApplySessionCost(null, activeChatKnown: true);
        Assert.False(offline.HasSessionCost);
        offline.ApplySessionCost(42.5d, activeChatKnown: true);
        Assert.True(offline.HasSessionCost);
        snapshot.Local.CurrentChat.TotalCredits = null;
        var recentOnly = Create(snapshot);
        recentOnly.ApplySessionCost(null, activeChatKnown: true);
        Assert.False(recentOnly.HasSessionCost);
        Assert.True(recentOnly.HasChat);
    }

    [Fact]
    public void CalculatesReportedCostAndLabelsLocalValuesAsEstimates()
    {
        var display = Create(Snapshot());

        Assert.Equal("$63.39", display.GitHubCostText);
        Assert.Equal("$0.01", UsageDisplay.DollarValuePerCreditText);
        Assert.Contains("not an invoice amount", display.GitHubCostNote);
        Assert.Equal("$26.88 estd.", display.LocalEstimatedCostText);
        Assert.Equal("$0.58 estd.", display.CurrentChatCostText);
        Assert.Equal(new[] { "$0.58 estd.", "$13.20 estd.", "$13.10 estd." }, display.Segments.Select(segment => segment.EstimatedCostText));
        Assert.Contains("$0.01 estd.", display.Bars[0].Tooltip);
        Assert.Equal("$63.39 at $0.01/credit (not an invoice amount)", display.AccountRows.Single(row => row.Label == "Calculated cost").Value);
        Assert.Equal("$26.88 estd.", display.LocalRows.Single(row => row.Label == "All local cost").Value);
        Assert.Equal("$13.78 estd.", display.LocalRows.Single(row => row.Label == "This repository cost").Value);
        Assert.Equal("$0.58 estd.", display.LocalRows.Single(row => row.Label == "This chat cost").Value);
        Assert.Contains("Local cost estimates use $0.01 per credit.", display.LocalNote);
    }

    [Fact]
    public void CostPrecisionIsPreservedAndUnavailableSourcesDoNotGetInventedValues()
    {
        var snapshot = Snapshot();
        snapshot.Account.Status = "unavailable";
        snapshot.Local.Status = "unavailable";
        var unavailable = Create(snapshot);
        Assert.Equal("unavailable", unavailable.GitHubCostText);
        Assert.Equal("unavailable", unavailable.LocalEstimatedCostText);
        Assert.Equal("$0.58 estd.", unavailable.CurrentChatCostText);

        snapshot.Account.Status = "available";
        snapshot.Account.Consumed = 999.5m;
        Assert.Equal("$9.995", Create(snapshot).GitHubCostText);
    }

    [Fact]
    public void FormatsFiguresWithSeparatorsAndPlainWording()
    {
        var display = Create(Snapshot());
        Assert.Equal("6,339 / 100,000", display.GitHubHeadline);
        Assert.Equal("6,339 / 100K", display.GitHubCompactHeadline);
        Assert.Equal("6,339 of 100,000 (6.3%)", display.GitHubSummary);
        Assert.Equal("GITHUB ACCOUNT · @octo · NOVEMBER", display.GitHubTitle);
        Assert.Equal("Resets 1 Dec 2026 · Synced 4:46 PM · Next 5:01 PM", display.ScheduleText);
        Assert.Equal("Month 39% elapsed", display.PaceText);
        Assert.DoesNotContain(display.AccountRows.Concat(display.LocalRows), row => row.Value.Contains("0000000") || row.Value.Contains("revision"));
    }

    [Fact]
    public void AccountHeadingNamesTheLoginOnlyWhenKnown()
    {
        var snapshot = Snapshot();
        snapshot.Account.Login = null;
        Assert.Equal("GITHUB ACCOUNT · NOVEMBER", Create(snapshot).GitHubTitle);
    }

    [Fact]
    public void SplitsLocalUseWithoutAddingItToGitHub()
    {
        var display = Create(Snapshot());
        Assert.Equal("2,688 total", display.LocalTotalText);
        Assert.Equal(new[] { 58m, 1320m, 1310m }, display.Segments.Select(s => s.Credits));
        Assert.Equal(new[] { "This chat", "Rest of this repo", "Other repos" }, display.Segments.Select(s => s.Label));
        Assert.Equal(2688m, display.Segments.Sum(s => s.Credits));
        Assert.Contains("includes this chat", display.LocalNote);
        Assert.Contains("not added to the GitHub total", display.LocalNote);
        Assert.Equal("This chat 58", display.ChatText);
    }

    [Fact]
    public void WholeChatTotalIsNotLimitedToTheNewestTwentyTurns()
    {
        var snapshot = Snapshot(turns: 25);
        snapshot.Local.CurrentChat.TotalCredits = 900;
        var display = Create(snapshot);
        Assert.Equal(20, display.Bars.Length);
        Assert.Equal("This chat 900", display.ChatText);
        snapshot.Local.CurrentChat.TotalCredits = null;
        Assert.Equal("This chat " + Enumerable.Range(1, 25).Sum(), Create(snapshot).ChatText);
    }

    [Fact]
    public void ClampsInconsistentSegmentsAndNeverGoesNegative()
    {
        var snapshot = Snapshot();
        snapshot.Local.RepositoryCredits = 10;
        snapshot.Local.CurrentChat.TotalCredits = 58;
        var display = Create(snapshot);
        Assert.All(display.Segments, s => Assert.True(s.Credits >= 0));
        Assert.Equal(2688m, display.Segments.Sum(s => s.Credits));
    }

    [Fact]
    public void NoActiveChatKeepsRepositorySplitAndHidesChatParts()
    {
        var snapshot = Snapshot();
        snapshot.Local.CurrentChat = new CurrentChatUsage();
        var display = Create(snapshot);
        Assert.False(display.HasChat);
        Assert.Empty(display.Bars);
        Assert.Equal("No active chat", display.ChatText);
        Assert.Equal(new[] { LocalSegmentKind.RepositoryRest, LocalSegmentKind.Other }, display.Segments.Select(s => s.Kind));
        Assert.Contains("Repo total includes any chats", display.LocalNote);
    }

    [Fact]
    public void UnknownRepositoryDoesNotInventARepositoryShare()
    {
        var snapshot = Snapshot();
        snapshot.Local.RepositoryCredits = null;
        var display = Create(snapshot);
        Assert.DoesNotContain(display.Segments, s => s.Kind == LocalSegmentKind.RepositoryRest);
        Assert.Equal("Rest of local use", display.Segments.Last().Label);
        var row = display.LocalRows.Single(r => r.Label == "This repository");
        Assert.StartsWith("unavailable (", row.Value);
        Assert.DoesNotContain("unavailable credits", row.Value);
    }

    [Fact]
    public void UnavailableLocalAndAccountAreExplicitNotZero()
    {
        var snapshot = Snapshot();
        snapshot.Local.Status = "unavailable";
        snapshot.Account.Status = "unavailable";
        var display = Create(snapshot);
        Assert.Equal("unavailable", display.LocalTotalText);
        Assert.Empty(display.Segments);
        Assert.Equal(GitHubLevel.Unavailable, display.Level);
        Assert.Null(display.UsedFraction);
        Assert.Equal("GitHub credits unavailable", display.GitHubHeadline);
        snapshot.Account.Status = "signed-out";
        Assert.Equal("Not signed in", Create(snapshot).GitHubHeadline);
        Assert.Equal(GitHubLevel.SignedOut, Create(snapshot).Level);
    }

    [Theory]
    [InlineData("unavailable", "quota-unavailable", ProblemSeverity.Warning, "No usage figures for @octo")]
    [InlineData("unavailable", "unsupported-plan", ProblemSeverity.Warning, "Plan not supported")]
    [InlineData("error", "github-request-timeout", ProblemSeverity.Warning, "GitHub request timed out")]
    [InlineData("error", "github-request-failed", ProblemSeverity.Warning, "GitHub request failed")]
    [InlineData("rate-limited", "github-rate-limited", ProblemSeverity.Warning, "GitHub is limiting requests")]
    [InlineData("error", "secure-storage-failed", ProblemSeverity.Error, "Credential storage failed")]
    [InlineData("error", "profile-mismatch", ProblemSeverity.Error, "Account mismatch")]
    public void AccountProblemsShowTitleSeverityAndCode(string status, string code, ProblemSeverity severity, string title)
    {
        var snapshot = Snapshot();
        snapshot.Account.Status = status;
        snapshot.Account.ErrorCode = code;
        snapshot.Account.Consumed = null;
        snapshot.Account.Allowance = null;
        var display = Create(snapshot);
        Assert.NotNull(display.AccountProblem);
        Assert.Equal(title, display.AccountProblem!.Title);
        Assert.Equal(severity, display.AccountProblem.Severity);
        Assert.Equal(code, display.AccountProblem.Code);
        Assert.Equal(title, display.GitHubHeadline);
        Assert.Equal(severity, display.Severity);
        Assert.Contains("Error code: " + code, display.ProblemTooltip);
    }

    [Fact]
    public void SkippedAndNotSyncedAreNotProblems()
    {
        foreach (var (status, code) in new[] { ("skipped", null), ("unavailable", "not-synced"), ("unavailable", null) })
        {
            var snapshot = Snapshot();
            snapshot.Account.Status = status;
            snapshot.Account.ErrorCode = code;
            var display = Create(snapshot);
            Assert.False(display.HasProblem);
            Assert.Null(display.Severity);
            Assert.Equal("", display.ProblemTooltip);
        }
    }

    [Theory]
    [InlineData(null, "Sign in to see account credits.")]
    [InlineData("authorization-expired", "GitHub rejected the saved sign-in")]
    public void SignedOutIsAnAmberWarningThatKeepsTheSignInState(string? code, string detail)
    {
        var snapshot = Snapshot();
        snapshot.Account.Status = "signed-out";
        snapshot.Account.ErrorCode = code;
        var display = Create(snapshot);
        Assert.Equal(GitHubLevel.SignedOut, display.Level);
        Assert.Equal(ProblemSeverity.Warning, display.Severity);
        Assert.Equal("Not signed in", display.AccountProblem!.Title);
        Assert.Equal(code, display.AccountProblem.Code);
        Assert.Contains(detail, display.AccountProblem.Detail);
        Assert.Contains("Not signed in", display.ProblemTooltip);
    }

    [Fact]
    public void ProblemsAreNotShownWhileOffline()
    {
        var snapshot = Snapshot();
        snapshot.Account.Status = "error";
        snapshot.Account.ErrorCode = "github-request-failed";
        Assert.False(Create(snapshot, connected: false).HasProblem);
    }

    [Fact]
    public void LocalProblemsMapToSeverityAndIgnoreInformationalCodes()
    {
        var snapshot = Snapshot();
        snapshot.Local.ErrorCode = "history_tool_missing";
        var display = Create(snapshot);
        Assert.Equal("Local", display.LocalProblem!.Scope);
        Assert.Equal(ProblemSeverity.Error, display.Severity);
        Assert.Null(display.AccountProblem);
        snapshot.Local.ErrorCode = "history_watch_error";
        Assert.Equal(ProblemSeverity.Warning, Create(snapshot).Severity);
        foreach (var informational in new[] { "history_not_recorded", "history_no_turns", "history_session_unavailable" })
        {
            snapshot.Local.ErrorCode = informational;
            Assert.False(Create(snapshot).HasProblem);
        }
    }

    [Fact]
    public void UnsupportedHistoryFormatExplainsTheRequiredToolUpdate()
    {
        var snapshot = Snapshot();
        snapshot.Local.ErrorCode = "history_schema_mismatch";
        var display = Create(snapshot);
        Assert.Equal("Chat history format not supported", display.LocalProblem!.Title);
        Assert.Equal(ProblemSeverity.Error, display.LocalProblem.Severity);
        Assert.Contains("Update the chat history tool", display.LocalProblem.Detail);
        Assert.DoesNotContain("retries", display.LocalProblem.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TrayTooltipNamesTheAccountProblem()
    {
        var snapshot = Snapshot();
        snapshot.Account.Status = "unavailable";
        snapshot.Account.ErrorCode = "quota-unavailable";
        Assert.Contains("GitHub: No usage figures for @octo", Tip(snapshot));
    }

    [Fact]
    public void StaleOfflineAndPausedStatesAreDistinct()
    {
        Assert.False(Create(Snapshot()).IsStale);
        var stale = Create(Snapshot(asOf: Now.AddMinutes(-31)));
        Assert.True(stale.IsStale);
        Assert.Equal("Stale since 4:20 PM", stale.StateNote);
        var offline = Create(Snapshot(), connected: false);
        Assert.Equal("Usage tray not running", offline.StateNote);
        Assert.False(offline.IsConnected);
        var pausedSnapshot = Snapshot(asOf: Now.AddMinutes(-31));
        pausedSnapshot.IsPaused = true;
        var paused = Create(pausedSnapshot);
        Assert.False(paused.IsStale);
        Assert.Equal("Updates paused", paused.StateNote);
        Assert.Contains("Paused", paused.ScheduleText);
        Assert.Equal("Usage tray not running", Create(null, false).StateNote);
    }

    [Fact]
    public void VersionMismatchHasItsOwnWordingOnlyWhenOffline()
    {
        var mismatch = UsageDisplay.Create(null, false, Now, TimeZoneInfo.Utc, versionMismatch: true);
        Assert.True(mismatch.IsVersionMismatch);
        Assert.Equal("Update needed", mismatch.StateNote);
        Assert.Equal("Update needed", UsageDisplay.Create(Snapshot(), false, Now, TimeZoneInfo.Utc, versionMismatch: true).StateNote);
        Assert.False(UsageDisplay.Create(Snapshot(), true, Now, TimeZoneInfo.Utc, versionMismatch: true).IsVersionMismatch);
        Assert.False(Create(null, false).IsVersionMismatch);
        Assert.Contains("v1.2.3", UsageDisplay.VersionMismatchDetail("1.2.3"));
        Assert.DoesNotContain("(v", UsageDisplay.VersionMismatchDetail(""));
    }

    [Theory]
    [InlineData(200, 20, 20)]
    [InlineData(100, 20, 16)]
    [InlineData(36, 20, 6)]
    [InlineData(23, 20, 0)]
    [InlineData(0, 20, 0)]
    [InlineData(200, 7, 7)]
    [InlineData(200, 3, 0)]
    public void BarCountShowsAsManyAsFitAndHidesBelowFour(double width, int available, int expected) =>
        Assert.Equal(expected, UsageDisplay.BarCountFor(width, available));

    [Theory]
    [InlineData(12, 1, 1)]
    [InlineData(5, 1, 0)]
    [InlineData(24, 3, 3)]
    public void LiveBarCountShowsAnyBarsThatFit(double width, int available, int expected) =>
        Assert.Equal(expected, UsageDisplay.BarCountFor(width, available, allowFewerThanMinimum: true));

    [Theory]
    [InlineData(true, false, false, true, false, false)]
    [InlineData(true, false, false, false, false, false)]
    [InlineData(true, false, false, true, true, true)]
    [InlineData(true, true, false, true, false, true)]
    [InlineData(true, false, true, true, false, true)]
    [InlineData(true, true, false, false, false, true)]
    [InlineData(true, false, true, false, false, true)]
    [InlineData(false, false, false, true, true, false)]
    [InlineData(false, true, true, true, true, false)]
    public void CompactProgressKeepsLocalTrackingQuiet(bool connected, bool manual, bool waiting,
        bool refreshing, bool accountRefreshing, bool expected)
    {
        var snapshot = new UsageSnapshot { IsRefreshing = refreshing, IsAccountRefreshing = accountRefreshing };
        Assert.Equal(expected, UsageDisplay.ShowRefreshProgress(snapshot, connected, manual, waiting));
    }

    [Fact]
    public void MissingSnapshotDoesNotAnimateUnlessAUserActionIsWaiting()
    {
        Assert.False(UsageDisplay.ShowRefreshProgress(null, true, false, false));
        Assert.True(UsageDisplay.ShowRefreshProgress(null, true, true, false));
        Assert.True(UsageDisplay.ShowRefreshProgress(null, true, false, true));
        Assert.False(UsageDisplay.ShowRefreshProgress(null, false, true, true));
    }

    [Theory]
    [InlineData(0, 24, 4, 4)]
    [InlineData(1, 24, 4, 24)]
    [InlineData(0.25, 24, 4, 14)]
    [InlineData(2, 24, 4, 24)]
    [InlineData(-1, 24, 4, 4)]
    public void BarHeightUsesSquareRootScaleWithinLimits(double fraction, double max, double min, double expected) =>
        Assert.Equal(expected, UsageDisplay.BarHeightFor(fraction, max, min), 6);

    [Fact]
    public void SmallTurnsStayVisibleNextToALargeOne()
    {
        // 6 of 60 credits: linear scaling gave about 2 px of 24; the square-root scale gives well over 10.
        Assert.True(UsageDisplay.BarHeightFor(6d / 60d, 24, 4) > 10);
    }

    [Theory]
    [InlineData(200, 20, 10)]
    [InlineData(100, 20, 6)]
    [InlineData(1000, 5, 16)]
    [InlineData(60, 5, 12)]
    [InlineData(10, 5, 6)]
    [InlineData(0, 5, 6)]
    [InlineData(100, 0, 6)]
    public void BarSlotGrowsWithSpareRoomWithinLimits(double width, int count, double expected) =>
        Assert.Equal(expected, UsageDisplay.BarSlotFor(width, count));

    [Fact]
    public void BarsAreOrderedScaledAndLabelledWithoutZeroForUnknown()
    {
        var snapshot = Snapshot(turns: 4);
        snapshot.Local.CurrentChat.Turns[1].Credits = null;
        var display = Create(snapshot);
        Assert.Equal(new[] { 0, 1, 2, 3 }, display.Bars.Select(b => b.TurnIndex));
        Assert.Equal(1.0, display.Bars[3].Fraction);
        Assert.True(display.Bars[3].IsNewest);
        Assert.Contains("unavailable credits", display.Bars[1].Tooltip);
        Assert.Equal("LAST 4 TURNS", display.BarsCaption);
        Assert.Equal("last 4", display.LastText);
        Assert.Equal("Last 4 · Avg 2.7 · Max 4", display.BarsSummary);
    }

    [Fact]
    public void DetailRowsKeepEveryFieldTheOldWindowShowed()
    {
        var display = Create(Snapshot());
        var account = display.AccountRows.ToDictionary(r => r.Label, r => r.Value);
        Assert.Equal("octo", account["Account"]);
        Assert.Equal("6,339 (6.3% of allowance)", account["Used"]);
        Assert.Equal("100,000", account["Allowance"]);
        Assert.Equal("93,661", account["Reported remaining"]);
        Assert.Equal("github-premium-interactions", account["Unit"]);
        Assert.Equal("GitHub", account["Source"]);
        Assert.Contains("1 Dec 2026", account["Resets"]);
        Assert.True(account.ContainsKey("Last sync") && account.ContainsKey("Next sync"));
        var local = display.LocalRows.ToDictionary(r => r.Label, r => r.Value);
        Assert.Equal("2026-11", local["Month (UTC)"]);
        Assert.Equal("input 1,234,567 · output 4,321", local["Tokens processed"]);
        Assert.Equal("2,688 credits", local["All local use"]);
        Assert.Contains("1,378 credits", local["This repository"]);
        Assert.True(local.ContainsKey("As of"));
        Assert.Equal("0123456789abcdef".Substring(0, 8), display.DiagnosticRows[0].Value);
    }

    [Fact]
    public void ErrorCodesAppearOnlyAsProblemRows()
    {
        var snapshot = Snapshot();
        snapshot.Account.ErrorCode = "unsupported-billing";
        snapshot.Local.ErrorCode = "history_tool_missing";
        var display = Create(snapshot);
        Assert.Contains(display.AccountRows, r => r.Label == "Problem" && r.Value == "unsupported-billing");
        Assert.Contains(display.LocalRows, r => r.Label == "Problem" && r.Value == "Chat history tool not found (history_tool_missing)");
    }

    private static string Tip(UsageSnapshot? snapshot) => UsageDisplay.TrayTooltip(snapshot, Now, TimeZoneInfo.Utc);

    [Fact]
    public void TrayTooltipShowsPercentAndSyncTimes()
    {
        var tip = Tip(Snapshot());
        Assert.Contains("Copilot 6.3% used (6,339 of 100,000)", tip);
        Assert.Contains("Last synced 4:46 PM · next 5:01 PM", tip);
        Assert.DoesNotContain("Updates paused", tip);
    }

    [Fact]
    public void TrayTooltipExplainsSignedOutAndPausedAndErrors()
    {
        var signedOut = Snapshot();
        signedOut.Account = new AccountUsage { Status = "signed-out" };
        Assert.Contains("Not signed in to GitHub", Tip(signedOut));
        Assert.Contains("Full details", Tip(signedOut));

        var paused = Snapshot();
        paused.IsPaused = true;
        var pausedTip = Tip(paused);
        Assert.Contains("Updates paused", pausedTip);
        Assert.DoesNotContain("next", pausedTip);

        var failed = Snapshot();
        failed.Account.Status = "error";
        failed.Account.ErrorCode = "github-request-timeout";
        Assert.Contains("GitHub error: timed out", Tip(failed));
        Assert.Contains("retry 5:01 PM", Tip(failed));

        var expired = Snapshot();
        expired.Account = new AccountUsage { Status = "signed-out", ErrorCode = "authorization-expired" };
        Assert.Contains("sign-in expired", Tip(expired));
        Assert.Contains("Starting", Tip(null));
    }

    [Fact]
    public void TrayTooltipNeverExceedsTheWindowsLimitOrSplitsLines()
    {
        var snapshot = Snapshot(112000);
        snapshot.IsPaused = true;
        snapshot.Local.Status = "unavailable";
        var tip = Tip(snapshot);
        Assert.InRange(tip.Length, 1, UsageDisplay.TrayTooltipLimit);
        Assert.Contains("over allowance", tip);
    }
}
