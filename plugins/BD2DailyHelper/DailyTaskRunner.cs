using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using BepInEx.Logging;
using Proto.Design.common;
using Proto.Net;
using UnityEngine;

namespace BD2DailyHelper;

internal sealed class DailyPreviewSnapshot
{
    public int ActivePassCount;
    public int ClaimablePassCount;
    public int ClaimableNormalAchievements;
    public int ClaimableTitleAchievements;
    public int ClaimableAchievementLevels;
    public int MirrorFreeTickets;
    public int MirrorPaidTickets;
    public bool MirrorRunning;
    public int ColosseumFreeTickets;
    public int ColosseumPaidTickets;
    public bool ColosseumRunning;

    public int TotalClaimableAchievements =>
        ClaimableNormalAchievements + ClaimableTitleAchievements + ClaimableAchievementLevels;
}

internal sealed partial class DailyTaskRunner
{
    private const float NetworkTimeoutSeconds = 12f;
    private const float StepDelaySeconds = 0.25f;

    private readonly GameBridge bridge;
    private readonly ManualLogSource logger;

    internal bool IsBusy { get; private set; }

    internal DailyTaskRunner(GameBridge bridge, ManualLogSource logger)
    {
        this.bridge = bridge;
        this.logger = logger;
    }

    internal DailyPreviewSnapshot BuildSnapshot()
    {
        var snap = new DailyPreviewSnapshot();
        if (!bridge.IsReady) return snap;

        try
        {
            var userDb = bridge.GetUserDbInfo();
            var passes = GetEligiblePasses(userDb);
            snap.ActivePassCount = passes.Count;
            foreach (var pass in passes)
            {
                if (bridge.HasClaimablePassMissions(pass.Id) || bridge.HasClaimablePassRewards(pass.Id))
                    snap.ClaimablePassCount++;
            }

            snap.ClaimableNormalAchievements = bridge.GetClaimableAchievements(0).Count;
            snap.ClaimableTitleAchievements = bridge.GetClaimableAchievements(1).Count;
            if (userDb != null)
            {
                snap.ClaimableAchievementLevels =
                    DailyHelperPlanner.BuildUserLevelRewardIds(userDb.LevelReward, userDb.UserExpToLevel).Count;
                snap.MirrorFreeTickets = userDb.PvpTicket;
                snap.MirrorPaidTickets = userDb.PvpTicketStack;
                snap.ColosseumFreeTickets = userDb.ColosseumApFree;
                snap.ColosseumPaidTickets = userDb.ColosseumAp;
            }

            snap.MirrorRunning = bridge.IsBackgroundBattleRunning(Define_BattleModeType.Pvp);
            snap.ColosseumRunning = bridge.IsBackgroundBattleRunning(Define_BattleModeType.Colosseum);
        }
        catch (Exception ex)
        {
            logger.LogWarning("BuildSnapshot failed: " + ex.Message);
        }

        return snap;
    }

    internal IEnumerator RunAll(
        DailyHelperSettings settings,
        Action<string> reportProgress,
        Action<string> onFinished)
    {
        if (IsBusy)
        {
            onFinished("已有任务正在执行中，请稍候");
            yield break;
        }

        if (!DailyHelperPlanner.HasAnyTaskEnabled(settings))
        {
            onFinished("未启用任何任务，请先在上方开启至少一项配置");
            yield break;
        }

        IsBusy = true;
        var summaries = new List<string>();
        try
        {
            if (DailyHelperPlanner.IsPassTaskEnabled(settings))
            {
                string? passMsg = null;
                yield return RunPassesInternal(settings, reportProgress, msg => passMsg = msg);
                if (!string.IsNullOrEmpty(passMsg)) summaries.Add(passMsg!);
                yield return new WaitForSecondsRealtime(StepDelaySeconds);
            }
            else
            {
                summaries.Add("通行证: 已跳过");
            }

            if (DailyHelperPlanner.IsAchievementTaskEnabled(settings))
            {
                string? achMsg = null;
                yield return RunAchievementsInternal(settings, reportProgress, msg => achMsg = msg);
                if (!string.IsNullOrEmpty(achMsg)) summaries.Add(achMsg!);
                yield return new WaitForSecondsRealtime(StepDelaySeconds);
            }
            else
            {
                summaries.Add("成就: 已跳过");
            }

            if (DailyHelperPlanner.IsArenaTaskEnabled(settings))
            {
                string? arenaMsg = null;
                yield return RunArenaInternal(settings, reportProgress, msg => arenaMsg = msg);
                if (!string.IsNullOrEmpty(arenaMsg)) summaries.Add(arenaMsg!);
            }
            else
            {
                summaries.Add("竞技场: 已跳过");
            }
        }
        finally
        {
            IsBusy = false;
        }

        onFinished(summaries.Count > 0 ? string.Join(" | ", summaries) : "执行完成");
    }

    internal IEnumerator RunPasses(
        DailyHelperSettings settings,
        Action<string> reportProgress,
        Action<string> onFinished)
    {
        if (IsBusy)
        {
            onFinished("已有任务正在执行中，请稍候");
            yield break;
        }

        IsBusy = true;
        string result = "";
        try
        {
            yield return RunPassesInternal(settings, reportProgress, msg => result = msg);
        }
        finally
        {
            IsBusy = false;
        }
        onFinished(result);
    }

    internal IEnumerator RunAchievements(
        DailyHelperSettings settings,
        Action<string> reportProgress,
        Action<string> onFinished)
    {
        if (IsBusy)
        {
            onFinished("已有任务正在执行中，请稍候");
            yield break;
        }

        IsBusy = true;
        string result = "";
        try
        {
            yield return RunAchievementsInternal(settings, reportProgress, msg => result = msg);
        }
        finally
        {
            IsBusy = false;
        }
        onFinished(result);
    }

    internal IEnumerator RunArena(
        DailyHelperSettings settings,
        Action<string> reportProgress,
        Action<string> onFinished)
    {
        if (IsBusy)
        {
            onFinished("已有任务正在执行中，请稍候");
            yield break;
        }

        IsBusy = true;
        string result = "";
        try
        {
            yield return RunArenaInternal(settings, reportProgress, msg => result = msg);
        }
        finally
        {
            IsBusy = false;
        }
        onFinished(result);
    }

    private IEnumerator RunPassesInternal(
        DailyHelperSettings settings,
        Action<string> reportProgress,
        Action<string> setSummary)
    {
        reportProgress("正在同步通行证与任务数据...");
        bool missionSynced = false;
        bridge.SendEventMissionInfo(() => missionSynced = true);
        bridge.SendPassInfo();
        yield return WaitForFlag(() => missionSynced, NetworkTimeoutSeconds);
        yield return new WaitForSecondsRealtime(0.35f);

        var userDb = bridge.GetUserDbInfo();
        var passes = GetEligiblePasses(userDb);
        int missionClearRequests = 0;
        int passRewardClaimed = 0;

        foreach (var pass in passes)
        {
            string passName = bridge.GetLocalText(pass.PassNameTextId, $"Pass#{pass.Id}");

            if (settings.ClaimPassMissions && pass.ExpEventMissionGroupId > 0 && bridge.HasClaimablePassMissions(pass.Id))
            {
                var emGroup = bridge.GetEventMissionGroupByPassId(pass.Id);
                if (emGroup != null && emGroup.MissionGroupId.Count > 0)
                {
                    int maxTab = Math.Min(bridge.GetLargestOpenTabIndex(emGroup), emGroup.MissionGroupId.Count - 1);
                    for (int round = 0; round < 2; round++)
                    {
                        if (!bridge.HasClaimablePassMissions(pass.Id)) break;

                        var claimableTabIndices = FindClaimableTabIndices(emGroup, maxTab);
                        if (claimableTabIndices.Count == 0)
                        {
                            // Fallback when a condition=0 mission is ready without a DB record yet.
                            for (int idx = 0; idx <= maxTab; idx++) claimableTabIndices.Add(idx);
                        }

                        bool anySentInRound = false;
                        foreach (int tabIdx in claimableTabIndices)
                        {
                            int groupId = emGroup.MissionGroupId[tabIdx];
                            reportProgress($"正在领取通行证任务：{passName} (页签 {tabIdx + 1})...");
                            bool done = false;
                            bridge.SendMissionClearAllForGroup(groupId, emGroup.Id, tabIdx, () => done = true);
                            missionClearRequests++;
                            anySentInRound = true;
                            yield return WaitForFlag(() => done, NetworkTimeoutSeconds);
                            yield return new WaitForSecondsRealtime(StepDelaySeconds);
                        }

                        if (!anySentInRound) break;
                    }
                }
            }

            if (settings.ClaimPassRewards && bridge.HasClaimablePassRewards(pass.Id))
            {
                reportProgress($"正在领取通行证奖励：{passName}...");
                bool done = false;
                bridge.SendPassRewardAll(pass.Id, () => done = true);
                passRewardClaimed++;
                yield return WaitForFlag(() => done, NetworkTimeoutSeconds);
                yield return new WaitForSecondsRealtime(StepDelaySeconds);
            }
        }

        bridge.RefreshRedDots();

        if (missionClearRequests == 0 && passRewardClaimed == 0)
            setSummary("通行证: 暂无可领取");
        else
            setSummary($"通行证: 已领 {missionClearRequests} 组任务 / {passRewardClaimed} 个通行证奖励");
        logger.LogInfo($"Pass run complete: missions={missionClearRequests}, rewards={passRewardClaimed}");
    }

    private IEnumerator RunAchievementsInternal(
        DailyHelperSettings settings,
        Action<string> reportProgress,
        Action<string> setSummary)
    {
        reportProgress("正在同步成就数据...");
        bool infoDone = false;
        bridge.SendAchievementInfo(() => infoDone = true);
        yield return WaitForFlag(() => infoDone, NetworkTimeoutSeconds);

        int normalClaimed = 0;
        int titleClaimed = 0;
        int levelClaimed = 0;

        if (settings.ClaimAchievements)
        {
            var normalList = bridge.GetClaimableAchievements(0);
            if (normalList.Count > 0)
            {
                reportProgress($"正在领取 {normalList.Count} 项常规成就...");
                bool done = false;
                bridge.SendAchievementClear(normalList, 0, () => done = true);
                normalClaimed = normalList.Count;
                yield return WaitForFlag(() => done, NetworkTimeoutSeconds);
                yield return new WaitForSecondsRealtime(StepDelaySeconds);
            }

            var titleList = bridge.GetClaimableAchievements(1);
            if (titleList.Count > 0)
            {
                reportProgress($"正在领取 {titleList.Count} 项称号成就...");
                bool done = false;
                bridge.SendAchievementClear(titleList, 1, () => done = true);
                titleClaimed = titleList.Count;
                yield return WaitForFlag(() => done, NetworkTimeoutSeconds);
                yield return new WaitForSecondsRealtime(StepDelaySeconds);
            }
        }

        if (settings.ClaimAchievementLevelRewards)
        {
            var userDb = bridge.GetUserDbInfo();
            if (userDb != null)
            {
                var levelIds = DailyHelperPlanner.BuildUserLevelRewardIds(userDb.LevelReward, userDb.UserExpToLevel);
                if (levelIds.Count > 0)
                {
                    reportProgress($"正在领取 {levelIds.Count} 级成就等级奖励...");
                    bridge.SendUserLevelReward(levelIds);
                    levelClaimed = levelIds.Count;
                    yield return new WaitForSecondsRealtime(0.5f);
                }
            }
        }

        bridge.RefreshRedDots();

        if (normalClaimed == 0 && titleClaimed == 0 && levelClaimed == 0)
            setSummary("成就: 暂无可领取");
        else
            setSummary($"成就: 成就 {normalClaimed} + 称号 {titleClaimed} + 等级 {levelClaimed}");
        logger.LogInfo($"Achievement run complete: normal={normalClaimed}, title={titleClaimed}, levels={levelClaimed}");
    }

    private IEnumerator RunArenaInternal(
        DailyHelperSettings settings,
        Action<string> reportProgress,
        Action<string> setSummary)
    {
        var parts = new List<string>();

        if (settings.MirrorWarEnabled)
        {
            string? msg = null;
            yield return RunSingleArenaMode(
                Define_BattleModeType.Pvp,
                "镜中之战",
                supportsBoost: true,
                settings,
                reportProgress,
                m => msg = m);
            if (!string.IsNullOrEmpty(msg)) parts.Add(msg!);
            yield return new WaitForSecondsRealtime(StepDelaySeconds);
        }

        if (settings.ColosseumEnabled)
        {
            string? msg = null;
            yield return RunSingleArenaMode(
                Define_BattleModeType.Colosseum,
                "黄金斗兽场",
                supportsBoost: false,
                settings,
                reportProgress,
                m => msg = m);
            if (!string.IsNullOrEmpty(msg)) parts.Add(msg!);
        }

        setSummary(parts.Count > 0 ? string.Join(" / ", parts) : "竞技场: 未启用任何模式");
    }

    private IEnumerator RunSingleArenaMode(
        Define_BattleModeType mode,
        string label,
        bool supportsBoost,
        DailyHelperSettings settings,
        Action<string> reportProgress,
        Action<string> setResult)
    {
        reportProgress($"正在检查{label}后台状态...");

        bool statusDone = false;
        BackgroundBattleStatusResponse? statusResp = null;
        int statusErr = 0;

        bridge.RequestBackgroundBattleStatus(
            mode,
            resp =>
            {
                statusResp = resp;
                statusDone = true;
            },
            (err, code) =>
            {
                statusErr = code != 0 ? code : err;
                statusDone = true;
            });

        yield return WaitForFlag(() => statusDone, NetworkTimeoutSeconds);

        if (bridge.IsBackgroundBattleRunning(mode) ||
            statusResp?.StateType == (int)Define_BackgroundBattleStateType.BbstRunning)
        {
            int doneCount = statusResp?.CompletedBattleCount ?? 0;
            int totalCount = statusResp?.TotalBattleCount ?? 0;
            setResult($"{label}: 后台运行中 ({doneCount}/{totalCount})");
            yield break;
        }

        if (statusErr != 0)
        {
            setResult($"{label}: 状态查询失败 (错误 {statusErr})");
            yield break;
        }

        var userDb = bridge.GetUserDbInfo();
        if (userDb == null)
        {
            setResult($"{label}: 玩家数据未就绪");
            yield break;
        }

        ArenaRunPlan plan;
        if (mode == Define_BattleModeType.Pvp)
        {
            var pvpDefault = bridge.GetPvpDefaultTable();
            int cost = pvpDefault != null && pvpDefault.PvpUseCoinCount > 0 ? pvpDefault.PvpUseCoinCount : 1;
            if (pvpDefault != null && pvpDefault.ApBoostMaxCount > 0 && settings.MirrorMultiplier > pvpDefault.ApBoostMaxCount)
            {
                setResult($"{label}: 超出当前倍率上限 {pvpDefault.ApBoostMaxCount}");
                yield break;
            }
            plan = DailyHelperPlanner.PlanArenaRun(
                userDb.PvpTicket,
                userDb.PvpTicketStack,
                settings.ArenaFreeTicketsOnly,
                cost,
                supportsBoost: true,
                battles: settings.MirrorBattles,
                multiplier: settings.MirrorMultiplier);
        }
        else
        {
            plan = DailyHelperPlanner.PlanArenaRun(
                userDb.ColosseumApFree,
                userDb.ColosseumAp,
                settings.ArenaFreeTicketsOnly,
                costPerBattle: 1,
                supportsBoost: false,
                battles: settings.ColosseumBattles,
                multiplier: 0);
        }

        if (!plan.CanRun)
        {
            setResult($"{label}: {(settings.ArenaFreeTicketsOnly ? "免费" : "")}入场资源不足，已跳过");
            yield break;
        }

        reportProgress($"正在启动{label}后台战斗 ({plan.BattleCount} 场{(supportsBoost && plan.BoostCount > 1 ? $" x{plan.BoostCount}" : "")})...");
        bool startDone = false;
        bool startOk = false;
        int startErr = 0;

        bool accepted = bridge.StartBackgroundBattle(
            mode,
            plan.BattleCount,
            plan.BoostCount,
            () =>
            {
                startOk = true;
                startDone = true;
            },
            (err, code) =>
            {
                startErr = code != 0 ? code : err;
                startOk = false;
                startDone = true;
            });

        if (!accepted)
        {
            setResult($"{label}: 启动被本地状态拒绝（可能刚结束未结算或未配置阵型）");
            yield break;
        }

        yield return WaitForFlag(() => startDone, NetworkTimeoutSeconds);

        if (startOk)
        {
            string boostTag = supportsBoost && plan.BoostCount > 1 ? $" x{plan.BoostCount}" : "";
            setResult($"{label}: 已后台开打 {plan.BattleCount} 场{boostTag}");
            logger.LogInfo($"Started background battle mode={mode}, count={plan.BattleCount}, boost={plan.BoostCount}");
        }
        else
        {
            setResult($"{label}: 启动失败 (错误 {startErr}，请确认已保存进攻阵型)");
            logger.LogWarning($"Background battle start failed mode={mode}, err={startErr}");
        }
    }

    private List<PassTable> GetEligiblePasses(UserDBInfo? userDb)
    {
        var all = bridge.GetValidPassTables();
        var eligible = new List<PassTable>(all.Count);
        foreach (var table in all)
        {
            if (table == null) continue;
            if (table.NewbiePassStep > 0 && userDb != null && userDb.NewbiePassStep != table.NewbiePassStep)
                continue;
            eligible.Add(table);
        }
        return eligible;
    }

    private List<int> FindClaimableTabIndices(EventMissionGroupTable emGroup, int maxTab)
    {
        var result = new List<int>();
        var dbList = bridge.GetEventMissionDbList();
        for (int i = 0; i <= maxTab; i++)
        {
            int groupId = emGroup.MissionGroupId[i];
            bool hasReady = dbList.Any(db =>
            {
                if (db.EventId != emGroup.Id || db.GroupId != groupId || db.IsComplete) return false;
                var table = bridge.GetMissionTableById(db.Id);
                return table != null && db.Value >= table.ConditionValue;
            });
            if (hasReady) result.Add(i);
        }
        return result;
    }

    private static IEnumerator WaitForFlag(Func<bool> predicate, float timeoutSeconds)
    {
        float deadline = Time.unscaledTime + timeoutSeconds;
        while (!predicate() && Time.unscaledTime < deadline)
            yield return null;
    }
}
