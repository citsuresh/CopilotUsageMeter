using System;
using System.Reflection;

namespace CopilotUsageMeter.Panel.Core
{
    public static class ActiveChatIdentity
    {
        public static string? Read(object? context)
        {
            if (context == null) return null;
            var type = context.GetType();
            var member = type.Name == "HarnessSessionViewModel" ? "SessionId"
                : type.Name == "HarnessChatViewModel" ? "DisplayedSessionId" : null;
            if (member == null) return null;
            var value = ReadMember(context, member);
            if (value == null)
            {
                var owner = ReadMember(context, type.Name == "HarnessSessionViewModel" ? "Session" : "Router");
                value = ReadMember(owner, member);
            }
            return Guid.TryParseExact(value?.ToString(), "D", out var id) ? id.ToString("D") : null;
        }

        public static object? ReadSessionCostSource(object? context, string? selectedId)
        {
            if (context?.GetType().Name != "HarnessSessionViewModel"
                || !Guid.TryParseExact(selectedId, "D", out var selected)
                || !string.Equals(Read(context), selected.ToString("D"), StringComparison.Ordinal)) return null;
            var source = ReadMember(ReadMember(context, "Composer"), "ContextUsage");
            return source?.GetType().Name == "ContextUsageViewModel" ? source : null;
        }

        public static double? ReadSessionCost(object? source)
        {
            if (source?.GetType().Name != "ContextUsageViewModel") return null;
            return ValidCost(ReadMember(source, "SessionCost"));
        }

        public const int MaximumResponseEntries = 5000;

        // Numeric per-response costs of the selected chat, oldest first, from the response footers Visual Studio shows;
        // completed footers only. Null when the chat or its log cannot be identified; never reads message text.
        public static double[]? ReadResponseCosts(object? context, string? selectedId) =>
            ReadResponseCosts(context, selectedId, out _);

        public static double[]? ReadResponseCosts(object? context, string? selectedId, out bool responseInProgress)
        {
            responseInProgress = false;
            if (context?.GetType().Name != "HarnessSessionViewModel"
                || !Guid.TryParseExact(selectedId, "D", out var selected)
                || !string.Equals(Read(context), selected.ToString("D"), StringComparison.Ordinal)) return null;
            if (!(ReadMember(ReadMember(context, "ChatLog"), "Entries") is System.Collections.IEnumerable entries)) return null;
            var costs = new System.Collections.Generic.List<double>();
            var seen = 0;
            foreach (var entry in entries)
            {
                if (++seen > MaximumResponseEntries)
                {
                    responseInProgress = false;
                    return null;
                }
                if (entry?.GetType().Name == "ChatResponseFooterContentViewModel"
                    && ReadMember(entry, "isPending") is bool pending && pending) responseInProgress = true;
                var cost = ReadResponseCost(entry);
                if (cost.HasValue) costs.Add(cost.Value);
            }
            return costs.ToArray();
        }

        public static double? ReadResponseCost(object? entry)
        {
            if (entry?.GetType().Name != "ChatResponseFooterContentViewModel") return null;
            if (!(ReadMember(entry, "hasResponseSummary") is bool summary) || !summary) return null;
            if (ReadMember(entry, "isPending") is bool pending && pending) return null;
            return ValidCost(ReadMember(entry, "responseCost"));
        }

        private static double? ValidCost(object? value) =>
            value is double cost && !double.IsNaN(cost) && !double.IsInfinity(cost) && cost >= 0 ? cost : (double?)null;

        private static object? ReadMember(object? owner, string member)
        {
            if (owner == null) return null;
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var type = owner.GetType();
            var property = type.GetProperty(member, flags);
            return property != null ? property.GetValue(owner) : type.GetField(member, flags)?.GetValue(owner);
        }
    }
}