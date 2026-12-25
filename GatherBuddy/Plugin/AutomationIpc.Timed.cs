using GatherBuddy.Classes;
using GatherBuddy.Enums;
using GatherBuddy.Interfaces;
using GatherBuddy.Time;
using System;
using System.Collections.Generic;

namespace GatherBuddy.Plugin;

public sealed partial class AutomationIpc
{
    private const int MaxTimedWindowItems = 200;

    /// <summary>
    /// Best current/next gathering window for each requested item, as computed by GatherBuddy's own
    /// <see cref="UptimeManager"/> (same data the gather window countdown uses). Request:
    /// <c>{"itemIds":[5111,5112]}</c>. Reply: <c>{ok, now, precog, items, rejected}</c>.
    /// </summary>
    [EzIPC("Timed.GetWindows")]
    public string TimedGetWindows(string requestJson)
        => OnFramework(() => BuildTimedWindows(requestJson), Error("Could not read the timed windows."));

    private string BuildTimedWindows(string requestJson)
    {
        if (!TryParse<TimedWindowsRequest>(requestJson, out var request, out var error))
        {
            return Error(error);
        }

        if (request.ItemIds == null || request.ItemIds.Count == 0)
        {
            return Error("Request had no item ids.");
        }

        var now = GatherBuddy.Time.ServerTime;
        var uptime = GatherBuddy.UptimeManager;
        var items = new List<object>();
        var rejected = new List<object>();
        var seen = new HashSet<uint>();
        foreach (var itemId in request.ItemIds)
        {
            if (itemId == 0 || !seen.Add(itemId))
            {
                continue;
            }

            if (items.Count + rejected.Count >= MaxTimedWindowItems)
            {
                break;
            }

            var item = ResolveGatherable(itemId);
            if (item == null)
            {
                rejected.Add(new { itemId, name = GetItemName(itemId), reason = "Not a gatherable item or fish." });
                continue;
            }

            if (uptime == null)
            {
                rejected.Add(new { itemId, name = item.Name[GatherBuddy.Language], reason = "GatherBuddy is not ready." });
                continue;
            }

            var (location, time) = uptime.BestLocation(item);
            var state = TimedState(time, now);
            long? start = state is "active" or "upcoming" ? time.Start.Time : null;
            long? end = state is "active" or "upcoming" ? time.End.Time : null;
            long? startIn = start.HasValue ? Math.Max(0, (time.Start - now) / RealTime.MillisecondsPerSecond) : null;
            long? endIn = end.HasValue ? Math.Max(0, (time.End - now) / RealTime.MillisecondsPerSecond) : null;
            var nodeType = location is GatheringNode node ? node.NodeType.ToString() : null;
            items.Add(new
            {
                itemId,
                name = item.Name[GatherBuddy.Language],
                kind = item is Fish ? "fish" : "gatherable",
                timed = start.HasValue,
                state,
                nodeType,
                territoryId = location?.Territory.Id ?? 0,
                territory = location?.Territory.Name ?? string.Empty,
                start,
                end,
                startInSeconds = startIn,
                endInSeconds = endIn,
            });
        }

        return Serialize(new
        {
            ok = true,
            now = now.Time,
            precog = GatherBuddy.Config.AutoGatherConfig.TimedNodePrecog,
            items,
            rejected,
        });
    }

    private static string TimedState(TimeInterval time, TimeStamp now)
    {
        if (time == TimeInterval.Always)
        {
            return "always";
        }

        if (time == TimeInterval.Never || time == TimeInterval.Invalid)
        {
            return "never";
        }

        if (time.InRange(now))
        {
            return "active";
        }

        return time.Start > now ? "upcoming" : "never";
    }

    private sealed class TimedWindowsRequest
    {
        public List<uint>? ItemIds { get; set; }
    }
}
