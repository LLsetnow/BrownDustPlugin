using System;

namespace BD2DailyHelper;

internal enum EventDifficulty { Normal, Hard }
internal enum EventBattleMode { None, Progress, Farm }

// Snapshot data comes from the active event, not from stored guesses. A null quantity means unknown.
internal sealed class EventBattleSnapshot
{
    internal bool Active { get; set; }
    internal bool Fresh { get; set; }
    internal int? FreeStamina { get; set; }
    internal int? PaidStamina { get; set; }
    internal int NormalUnlocked { get; set; }
    internal int NormalCleared { get; set; }
    internal int HardUnlocked { get; set; }
    internal int HardCleared { get; set; }
    internal bool Hard15AutoBattleAvailable { get; set; }
    internal Func<EventDifficulty, int, int?>? CostForStage { get; set; }
}

internal readonly struct EventBattlePlan
{
    internal readonly EventBattleMode Mode;
    internal readonly EventDifficulty Difficulty;
    internal readonly int Stage;
    internal readonly int Count;
    internal readonly int FreeCost;
    internal readonly string StopReason;

    internal EventBattlePlan(EventBattleMode mode, EventDifficulty difficulty, int stage, int count,
        int freeCost, string stopReason)
    {
        Mode = mode; Difficulty = difficulty; Stage = stage; Count = count;
        FreeCost = freeCost; StopReason = stopReason;
    }
}

internal static class EventBattlePlanner
{
    private const int LastStage = 15;

    internal static EventBattlePlan Next(EventBattleSnapshot snapshot, int maxNativeFarmCount)
    {
        EventBattlePlan Stop(string reason) => new(EventBattleMode.None, default, 0, 0, 0, reason);
        if (!snapshot.Active || !snapshot.Fresh) return Stop("event_snapshot_unavailable");
        if (!snapshot.FreeStamina.HasValue || snapshot.FreeStamina.Value < 0 ||
            !snapshot.PaidStamina.HasValue || snapshot.PaidStamina.Value < 0)
            return Stop("energy_split_unverified");
        if (snapshot.FreeStamina.Value == 0) return Stop("no_free_energy");
        if (!ValidProgress(snapshot.NormalUnlocked, snapshot.NormalCleared) ||
            !ValidProgress(snapshot.HardUnlocked, snapshot.HardCleared)) return Stop("progress_unverified");

        var difficulty = snapshot.HardUnlocked > 0 ? EventDifficulty.Hard : EventDifficulty.Normal;
        var stage = difficulty == EventDifficulty.Hard ? snapshot.HardUnlocked : snapshot.NormalUnlocked;
        int cleared = difficulty == EventDifficulty.Hard ? snapshot.HardCleared : snapshot.NormalCleared;
        if (stage == 0) return Stop("no_open_stage");

        bool farm = difficulty == EventDifficulty.Hard && stage == LastStage && snapshot.Hard15AutoBattleAvailable;
        if (!farm && stage <= cleared)
            return Stop(difficulty == EventDifficulty.Hard && stage == LastStage
                ? "native_auto_battle_locked" : "awaiting_new_unlock");
        if (farm && maxNativeFarmCount < 1) return Stop("native_batch_limit_unknown");

        int? cost = snapshot.CostForStage?.Invoke(difficulty, stage);
        if (!cost.HasValue || cost.Value < 1) return Stop("stage_cost_unverified");
        int affordable = snapshot.FreeStamina.Value / cost.Value;
        if (affordable < 1) return Stop("insufficient_free_energy");
        // Progress is deliberately one stage per fresh state. Never anticipate a difficulty transition.
        int count = farm ? Math.Min(affordable, maxNativeFarmCount) : 1;
        return new EventBattlePlan(farm ? EventBattleMode.Farm : EventBattleMode.Progress, difficulty,
            stage, count, count * cost.Value, "");
    }

    private static bool ValidProgress(int unlocked, int cleared)
        => cleared >= 0 && unlocked >= cleared && unlocked <= LastStage;
}
