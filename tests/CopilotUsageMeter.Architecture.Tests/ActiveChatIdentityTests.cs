using CopilotUsageMeter.Panel.Core;

namespace CopilotUsageMeter.Architecture.Tests;

public sealed class ActiveChatIdentityTests
{
    private const string Id = "00000000-0000-0000-0000-000000000001";

    [Fact]
    public void ReadsOnlyApprovedMembersWhetherFieldsOrProperties()
    {
        Assert.Equal(Id, ActiveChatIdentity.Read(new Fields.HarnessSessionViewModel(Id)));
        Assert.Equal(Id, ActiveChatIdentity.Read(new Fields.HarnessChatViewModel(Id)));
        Assert.Equal(Id, ActiveChatIdentity.Read(new Properties.HarnessSessionViewModel { SessionId = Id }));
        Assert.Equal(Id, ActiveChatIdentity.Read(new Properties.HarnessChatViewModel { DisplayedSessionId = Id }));
    }

    [Fact]
    public void MissingMalformedOrUnapprovedContextsStayUnavailable()
    {
        Assert.Null(ActiveChatIdentity.Read(null));
        Assert.Null(ActiveChatIdentity.Read(new { SessionId = Id }));
        Assert.Null(ActiveChatIdentity.Read(new Properties.HarnessSessionViewModel()));
        Assert.Null(ActiveChatIdentity.Read(new Properties.HarnessSessionViewModel { SessionId = "001" }));
    }

    [Fact]
    public void ReadsOnlyTheSessionAndRouterIdentityBridges()
    {
        Assert.Equal(Id, ActiveChatIdentity.Read(new Properties.HarnessSessionViewModel
        {
            Session = new BackendSession { SessionId = new OpaqueId(Id) }
        }));
        Assert.Equal(Id, ActiveChatIdentity.Read(new Properties.HarnessChatViewModel
        {
            Router = new RoutingModel { DisplayedSessionId = new OpaqueId(Id) }
        }));
        Assert.Null(ActiveChatIdentity.Read(new Properties.HarnessSessionViewModel { Session = new BackendSession() }));
        Assert.Null(ActiveChatIdentity.Read(new Properties.HarnessChatViewModel
        {
            Router = new RoutingModel { DisplayedSessionId = new OpaqueId("invalid") }
        }));
    }

    [Fact]
    public void SessionCostReadsOnlyTheSelectedSessionsComposerAndDoesNotCacheValues()
    {
        var source = new ContextUsageViewModel { SessionCost = 42.5d };
        var context = new Properties.HarnessSessionViewModel
        {
            Session = new BackendSession { SessionId = new OpaqueId(Id) },
            Composer = new PromptComposerViewModel { ContextUsage = source }
        };
        Assert.Same(source, ActiveChatIdentity.ReadSessionCostSource(context, Id));
        Assert.Equal(42.5d, ActiveChatIdentity.ReadSessionCost(source));
        source.SessionCost = 43.25d;
        Assert.Equal(43.25d, ActiveChatIdentity.ReadSessionCost(source));
        Assert.Null(ActiveChatIdentity.ReadSessionCostSource(context, "00000000-0000-0000-0000-000000000002"));
        Assert.Null(ActiveChatIdentity.ReadSessionCostSource(context, null));
        Assert.Null(ActiveChatIdentity.ReadSessionCostSource(new { SessionId = Id, Composer = context.Composer }, Id));
        Assert.Null(ActiveChatIdentity.ReadSessionCost(new { SessionCost = 42.5d }));
    }

    [Theory]
    [InlineData(0d, 0d)]
    [InlineData(12.75d, 12.75d)]
    [InlineData(-1d, null)]
    [InlineData(double.NaN, null)]
    [InlineData(double.PositiveInfinity, null)]
    [InlineData(double.NegativeInfinity, null)]
    [InlineData("12.75", null)]
    [InlineData(null, null)]
    public void SessionCostRequiresAFiniteNonNegativeNumericValue(object? value, double? expected)
    {
        Assert.Equal(expected, ActiveChatIdentity.ReadSessionCost(new ContextUsageViewModel { SessionCost = value }));
    }

    [Fact]
    public void SessionCostDoesNotReadTheComposerOfAnotherSessionAndDoesNotSwallowGetterFailures()
    {
        var context = new Guarded.HarnessSessionViewModel();
        Assert.Null(ActiveChatIdentity.ReadSessionCostSource(context, "00000000-0000-0000-0000-000000000002"));
        Assert.Throws<System.Reflection.TargetInvocationException>(() => ActiveChatIdentity.ReadSessionCostSource(context, Id));
        Assert.Null(ActiveChatIdentity.ReadSessionCostSource(new Properties.HarnessSessionViewModel { SessionId = Id }, Id));
    }

    [Fact]
    public void ResponseCostsReadOnlyCompletedNumericFootersOfTheSelectedSession()
    {
        var context = new Properties.HarnessSessionViewModel
        {
            SessionId = Id,
            ChatLog = new ChatLogViewModel
            {
                Entries = new object[]
                {
                    new { Text = "ignored" },
                    new ChatResponseFooterContentViewModel(5.9),
                    new ChatResponseFooterContentViewModel(1, hasResponseSummary: false),
                    new ChatResponseFooterContentViewModel(2, isPending: true),
                    new ChatResponseFooterContentViewModel(double.NaN),
                    new ChatResponseFooterContentViewModel(5.8)
                }
            }
        };
        var costs = ActiveChatIdentity.ReadResponseCosts(context, Id, out var responseInProgress);
        Assert.Equal(new[] { 5.9, 5.8 }, costs);
        Assert.True(responseInProgress);
        Assert.Null(ActiveChatIdentity.ReadResponseCosts(context, "00000000-0000-0000-0000-000000000002", out responseInProgress));
        Assert.False(responseInProgress);
        Assert.Null(ActiveChatIdentity.ReadResponseCosts(context, "00000000-0000-0000-0000-000000000002"));
        Assert.Null(ActiveChatIdentity.ReadResponseCosts(new { SessionId = Id, context.ChatLog }, Id));
        context.ChatLog.Entries = Enumerable.Repeat<object>(new ChatResponseFooterContentViewModel(1), ActiveChatIdentity.MaximumResponseEntries + 1);
        Assert.Null(ActiveChatIdentity.ReadResponseCosts(context, Id));
    }

    private sealed class BackendSession
    {
        public OpaqueId? SessionId { get; set; }
        public string Title => throw new InvalidOperationException("Must not read content.");
    }

    private sealed class RoutingModel
    {
        public OpaqueId? DisplayedSessionId { get; set; }
        public string CurrentSessionId => throw new InvalidOperationException("Unapproved identity.");
    }

    private sealed class OpaqueId(string value)
    {
        public override string ToString() => value;
    }

    private static class Fields
    {
        internal sealed class HarnessSessionViewModel
        {
            private readonly string SessionId;
            public HarnessSessionViewModel(string id) => SessionId = id;
        }
        internal sealed class HarnessChatViewModel
        {
            private readonly string DisplayedSessionId;
            public HarnessChatViewModel(string id) => DisplayedSessionId = id;
        }
    }

    private sealed class ChatLogViewModel
    {
        public System.Collections.IEnumerable? Entries { get; set; }
    }

    private sealed class ChatResponseFooterContentViewModel(double responseCost, bool hasResponseSummary = true, bool isPending = false)
    {
        private readonly double responseCost = responseCost;
        private readonly bool hasResponseSummary = hasResponseSummary;
        private readonly bool isPending = isPending;
        public string Text => throw new InvalidOperationException("Must not read content.");
    }

    private sealed class PromptComposerViewModel
    {
        public ContextUsageViewModel? ContextUsage { get; set; }
    }

    private sealed class ContextUsageViewModel
    {
        public object? SessionCost { get; set; }
        public string Title => throw new InvalidOperationException("Must not read content.");
    }

    private static class Guarded
    {
        internal sealed class HarnessSessionViewModel
        {
            public string SessionId => Id;
            public object Composer => throw new InvalidOperationException("Composer must not be read for another session.");
        }
    }

    private static class Properties
    {
        internal sealed class HarnessSessionViewModel
        {
            public string? SessionId { get; set; }
            public BackendSession? Session { get; set; }
            public PromptComposerViewModel? Composer { get; set; }
            public ChatLogViewModel? ChatLog { get; set; }
        }
        internal sealed class HarnessChatViewModel
        {
            public string? DisplayedSessionId { get; set; }
            public RoutingModel? Router { get; set; }
        }
    }
}