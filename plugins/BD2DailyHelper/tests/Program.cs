using System;
using BD2DailyHelper;

int count = 0;
void Check(bool ok, string message)
{
    if (!ok) throw new Exception(message);
    count++;
}

var defaults = new DailyHelperSettings();
Check(defaults.MirrorMultiplier == 40 && defaults.MirrorBattles == 1 && defaults.ColosseumBattles == 1, "Defaults");
var mirror = DailyHelperPlanner.PlanArenaRun(100, 0, true, 1, true, 1, 40);
Check(mirror.BattleCount == 1 && mirror.BoostCount == 40 && mirror.LeftoverTickets == 60, "Exact stake");
Check(!DailyHelperPlanner.PlanArenaRun(39, 100, true, 1, true, 1, 40).CanRun, "Free only");
Check(DailyHelperPlanner.PlanArenaRun(39, 1, false, 2, true, 2, 10).TicketsUsed == 40, "Mixed funds");
var gold = DailyHelperPlanner.PlanArenaRun(10, 0, true, 1, false, 3, 40);
Check(gold.BoostCount == 0 && gold.BattleCount == 3 && gold.TicketsUsed == 3, "Gold count only");
Check(!DailyHelperPlanner.PlanArenaRun(2, 0, true, 1, false, 3, 0).CanRun, "No partial run");
foreach (int invalid in new[] { 0, 41 })
    Check(!DailyHelperPlanner.PlanArenaRun(100, 0, true, 1, true, 1, invalid).CanRun, "Multiplier bounds");
Check(!DailyHelperPlanner.PlanArenaRun(100, 0, true, 1, true, int.MaxValue, 40).CanRun, "Overflow");
Check(DailyHelperPlanner.PlanArenaRun(10, 0, true, 1, true, 4, 1).TicketsUsed == 4, "Minimum multiplier");

// 7. Achievement level reward range
var lv1 = DailyHelperPlanner.BuildUserLevelRewardIds(10, 13);
Check(lv1.Count == 3 && lv1[0] == 11 && lv1[1] == 12 && lv1[2] == 13,
    "Level range 10->13 should claim 11, 12, 13");
var lv2 = DailyHelperPlanner.BuildUserLevelRewardIds(13, 13);
Check(lv2.Count == 0, "Equal levels should return empty");

// 8. Row-level enable toggles guard task execution
var cfg = new DailyHelperSettings();
Check(DailyHelperPlanner.IsPassTaskEnabled(cfg) &&
      DailyHelperPlanner.IsAchievementTaskEnabled(cfg) &&
      DailyHelperPlanner.IsArenaTaskEnabled(cfg) &&
      DailyHelperPlanner.HasAnyTaskEnabled(cfg),
    "Default settings must enable all 3 tasks");

cfg.PassEnabled = false;
Check(!DailyHelperPlanner.IsPassTaskEnabled(cfg) && DailyHelperPlanner.HasAnyTaskEnabled(cfg),
    "Disabling PassEnabled must disable Pass task even when sub-toggles are true");

cfg.PassEnabled = true;
cfg.ClaimPassMissions = false;
cfg.ClaimPassRewards = false;
Check(!DailyHelperPlanner.IsPassTaskEnabled(cfg),
    "Disabling both pass sub-toggles must disable Pass task");

cfg.AchievementsEnabled = false;
cfg.MirrorWarEnabled = false;
cfg.ColosseumEnabled = false;
Check(!DailyHelperPlanner.HasAnyTaskEnabled(cfg),
    "When all 3 rows are off, HasAnyTaskEnabled must be false");

Check(DailyHelperPlanner.ValidTalkTeam(new[] {1, 2, 3}, 3), "Three eligible characters");
Check(!DailyHelperPlanner.ValidTalkTeam(new[] {1, 2, 1}, 3), "No duplicate characters");
Check(!DailyHelperPlanner.ValidTalkTeam(new[] {1, 2}, 3), "Require three");
Check(!DailyHelperPlanner.ValidTalkTeam(new[] {1, 2, 3}, 2), "No stored points");
foreach (float w in new[] { 320f, 400f, 640f, 820f, 1080f, 1500f })
{
    foreach (var row in new[] { new[] { 200f, 200f, 170f }, new[] { 302f, 302f, 96f },
        new[] { 264f, 302f, 96f }, new[] { 210f, 210f, 210f, 130f } })
    {
        var p = TaskCardLayout.Arrange(w, row);
        Check(p.Slots.Length == row.Length, $"all controls visible at {w}");
        for (int i = 0; i < p.Slots.Length; i++)
        {
            var a = p.Slots[i];
            Check(a.Width > 0 && a.X >= 0f && a.X + a.Width <= w &&
                a.Y + TaskCardLayout.ControlHeight <= p.Height, $"control contained at {w}");
            Check(a.Y >= TaskCardLayout.HeaderHeight ||
                a.X >= TaskCardLayout.Padding + p.TextWidth + TaskCardLayout.Gap - 0.01f,
                $"control clears headings at {w}");
            for (int j = 0; j < i; j++)
            {
                var b = p.Slots[j];
                Check(a.X >= b.X + b.Width || a.Y >= b.Y + TaskCardLayout.ControlHeight,
                    $"controls do not overlap at {w}");
            }
        }
    }
}
var evt = new EventBattleSnapshot
{
    Active = true, Fresh = true, FreeStamina = 10, PaidStamina = 99,
    NormalUnlocked = 13, NormalCleared = 12, CostForStage = (_, _) => 3
};
var next = EventBattlePlanner.Next(evt, 12);
Check(next.Mode == EventBattleMode.Progress && next.Stage == 13 && next.Count == 1 &&
    next.Difficulty == EventDifficulty.Normal, "Start from furthest unlocked Normal stage");
evt.NormalUnlocked = evt.NormalCleared = 15;
Check(EventBattlePlanner.Next(evt, 12).StopReason == "awaiting_new_unlock", "Never repeat cleared Normal 15");
evt.HardUnlocked = 1;
next = EventBattlePlanner.Next(evt, 12);
Check(next.Difficulty == EventDifficulty.Hard && next.Stage == 1 && next.Count == 1, "Hard unlocked");
evt.HardUnlocked = 15; evt.HardCleared = 14;
Check(EventBattlePlanner.Next(evt, 12).Mode == EventBattleMode.Progress, "Fight unlocked Hard 15 once before auto is available");
evt.HardCleared = 15;
Check(EventBattlePlanner.Next(evt, 12).StopReason == "native_auto_battle_locked", "Clearing is not permission to auto-battle");
evt.Hard15AutoBattleAvailable = true;
next = EventBattlePlanner.Next(evt, 12);
Check(next.Mode == EventBattleMode.Farm && next.Stage == 15 && next.Count == 3 && next.FreeCost == 9,
    "Farm using only affordable free stamina");
Check(EventBattlePlanner.Next(evt, 2).Count == 2, "Respect native batch cap");
Check(EventBattlePlanner.Next(evt, 0).Mode == EventBattleMode.None, "Unknown native cap stops farm");
evt.FreeStamina = 2;
Check(EventBattlePlanner.Next(evt, 12).StopReason == "insufficient_free_energy", "No paid fallback");
evt.FreeStamina = 0;
Check(EventBattlePlanner.Next(evt, 12).StopReason == "no_free_energy", "Paid balance ignored as budget");
evt.FreeStamina = null;
Check(EventBattlePlanner.Next(evt, 12).StopReason == "energy_split_unverified", "Do not guess energy split");
evt.FreeStamina = 10; evt.PaidStamina = null;
Check(EventBattlePlanner.Next(evt, 12).StopReason == "energy_split_unverified", "Require both visible balances");
evt.PaidStamina = 99; evt.Fresh = false;
Check(EventBattlePlanner.Next(evt, 12).StopReason == "event_snapshot_unavailable", "Stale state never runs");
evt.Fresh = true; evt.CostForStage = (_, _) => null;
Check(EventBattlePlanner.Next(evt, 12).StopReason == "stage_cost_unverified", "Unknown stage cost stops");
evt.HardUnlocked = 16;
Check(EventBattlePlanner.Next(evt, 12).StopReason == "progress_unverified", "Invalid event progress stops");
Console.WriteLine($"BD2DailyHelper tests: {count} checks passed");
