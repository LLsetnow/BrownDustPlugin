using System;
using System.Collections.Generic;

namespace BD2DailyHelper;

public sealed class DailyHelperSettings
{
    public bool PassEnabled { get; set; } = true;
    public bool ClaimPassMissions { get; set; } = true;
    public bool ClaimPassRewards { get; set; } = true;
    public bool AchievementsEnabled { get; set; } = true;
    public bool ClaimAchievements { get; set; } = true;
    public bool ClaimAchievementLevelRewards { get; set; } = true;
    public bool MirrorWarEnabled { get; set; } = true;
    public bool ColosseumEnabled { get; set; } = true;
    public bool ArenaFreeTicketsOnly { get; set; } = true;
    public int MirrorMultiplier { get; set; } = 40;
    public int MirrorBattles { get; set; } = 1;
    public int ColosseumBattles { get; set; } = 1;
}

public readonly struct ArenaRunPlan
{
    public ArenaRunPlan(int battleCount, int boostCount, int ticketsUsed, int leftoverTickets)
    {
        BattleCount = battleCount;
        BoostCount = boostCount;
        TicketsUsed = ticketsUsed;
        LeftoverTickets = leftoverTickets;
    }

    public int BattleCount { get; }
    public int BoostCount { get; }
    public int TicketsUsed { get; }
    public int LeftoverTickets { get; }
    public bool CanRun => BattleCount > 0;
}

public static class DailyHelperPlanner
{
    public static bool ValidTalkTeam(int[] characters, int free) =>
        free >= 3 && characters.Length == 3 && Array.TrueForAll(characters, id => id > 0)
        && new HashSet<int>(characters).Count == 3;

    // A request is all-or-nothing. Never raise or lower the selected stake to fit the balance.
    public static ArenaRunPlan PlanArenaRun(int freeTickets, int paidTickets, bool freeTicketsOnly,
        int costPerBattle, bool supportsBoost, int battles, int multiplier)
    {
        int available = (int)Math.Min(int.MaxValue, (long)Math.Max(0, freeTickets)
            + (freeTicketsOnly ? 0 : Math.Max(0, paidTickets)));
        int boost = supportsBoost ? multiplier : 0;
        if (battles < 1 || costPerBattle < 1 || (supportsBoost && (boost < 1 || boost > 40)))
            return new ArenaRunPlan(0, 0, 0, available);
        long cost = (long)costPerBattle * Math.Max(1, boost);
        if (battles > available / cost)
            return new ArenaRunPlan(0, boost, 0, available);
        int used = (int)(cost * battles);
        return new ArenaRunPlan(battles, boost, used, available - used);
    }

    public static List<int> BuildUserLevelRewardIds(int claimedLevelReward, int currentExpLevel)
    {
        var ids = new List<int>();
        if (currentExpLevel <= claimedLevelReward) return ids;
        int start = Math.Max(1, claimedLevelReward + 1);
        for (int level = start; level <= currentExpLevel; level++)
            ids.Add(level);
        return ids;
    }

    public static bool IsPassTaskEnabled(DailyHelperSettings? settings)
        => settings != null && settings.PassEnabled && (settings.ClaimPassMissions || settings.ClaimPassRewards);

    public static bool IsAchievementTaskEnabled(DailyHelperSettings? settings)
        => settings != null && settings.AchievementsEnabled && (settings.ClaimAchievements || settings.ClaimAchievementLevelRewards);

    public static bool IsArenaTaskEnabled(DailyHelperSettings? settings)
        => settings != null && (settings.MirrorWarEnabled || settings.ColosseumEnabled);

    public static bool HasAnyTaskEnabled(DailyHelperSettings? settings)
        => IsPassTaskEnabled(settings) || IsAchievementTaskEnabled(settings) || IsArenaTaskEnabled(settings);
}
