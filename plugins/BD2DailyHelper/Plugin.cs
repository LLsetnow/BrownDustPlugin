using System;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace BD2DailyHelper;

[BepInPlugin(PluginId, "BD2 Daily Helper", "0.1.5")]
public sealed class Plugin : BaseUnityPlugin
{
    private const string PluginId = "local.bd2.dailyhelper";

    private static Plugin? instance;
    private readonly Harmony harmony = new(PluginId);
    private GameBridge bridge = null!;
    private DailyTaskRunner runner = null!;
    private DailySettlementTabInjector injector = null!;

    private ConfigEntry<bool> passEnabled = null!;
    private ConfigEntry<bool> claimPassMissions = null!;
    private ConfigEntry<bool> claimPassRewards = null!;
    private ConfigEntry<bool> achievementsEnabled = null!;
    private ConfigEntry<bool> claimAchievements = null!;
    private ConfigEntry<bool> claimAchievementLevelRewards = null!;
    private ConfigEntry<bool> mirrorWarEnabled = null!;
    private ConfigEntry<bool> colosseumEnabled = null!;
    private ConfigEntry<bool> arenaFreeTicketsOnly = null!;
    private ConfigEntry<int> mirrorMultiplier = null!;
    private ConfigEntry<int> mirrorBattles = null!;
    private ConfigEntry<int> colosseumBattles = null!;

    private string notice = "";
    private float noticeUntil;

    private void Awake()
    {
        instance = this;
        BindConfig();

        bridge = new GameBridge();
        if (!bridge.TryInitialize(Logger))
        {
            Logger.LogError("BD2DailyHelper disabled: game API signatures could not be resolved.");
            return;
        }

        runner = new DailyTaskRunner(bridge, Logger);
        injector = new DailySettlementTabInjector(
            bridge,
            runner,
            StartCoroutine,
            ReadSettings,
            SaveSettings,
            Notify,
            Logger);

        try
        {
            var ds = typeof(DailySettlementUI);
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

            var createMethod = ds.GetMethod("Create", flags, null, Type.EmptyTypes, null)
                ?? throw new MissingMethodException(ds.FullName, "Create");
            var setActiveMethod = ds.GetMethod("SetActive", flags, null, new[] { typeof(bool) }, null)
                ?? throw new MissingMethodException(ds.FullName, "SetActive");
            var onClickMethod = ds.GetMethod("OnClickUI", flags, null, new[] { typeof(GameObject) }, null)
                ?? throw new MissingMethodException(ds.FullName, "OnClickUI");

            harmony.Patch(createMethod, postfix: new HarmonyMethod(typeof(Plugin), nameof(DailyCreatePostfix)));
            harmony.Patch(setActiveMethod, postfix: new HarmonyMethod(typeof(Plugin), nameof(DailySetActivePostfix)));
            harmony.Patch(bridge.DailySetSettlementUiMethod, postfix: new HarmonyMethod(typeof(Plugin), nameof(DailySetSettlementPostfix)));
            harmony.Patch(bridge.DailySwitchTabMethod, prefix: new HarmonyMethod(typeof(Plugin), nameof(DailySwitchTabPrefix)));
            harmony.Patch(onClickMethod, prefix: new HarmonyMethod(typeof(Plugin), nameof(DailyOnClickPrefix)));

            Logger.LogInfo("BD2DailyHelper hooks ready (DailySettlement tab + Pass/Achievement/BackgroundArena).");
        }
        catch (Exception ex)
        {
            harmony.UnpatchSelf();
            Logger.LogError("BD2DailyHelper failed to patch DailySettlementUI: " + ex);
        }
    }

    private void BindConfig()
    {
        passEnabled = Config.Bind("Pass", "PassEnabled", true, "一键完成时包含通行证任务与奖励");
        claimPassMissions = Config.Bind("Pass", "ClaimPassMissions", true, "自动领取所有通行证任务经验");
        claimPassRewards = Config.Bind("Pass", "ClaimPassRewards", true, "自动领取所有通行证等级奖励");
        achievementsEnabled = Config.Bind("Achievement", "AchievementsEnabled", true, "一键完成时包含成就与等级奖励");
        claimAchievements = Config.Bind("Achievement", "ClaimAchievements", true, "自动领取常规成就与称号成就");
        claimAchievementLevelRewards = Config.Bind("Achievement", "ClaimAchievementLevelRewards", true, "自动领取成就等级奖励");
        mirrorWarEnabled = Config.Bind("Arena", "MirrorWarEnabled", true, "后台竞技场包含镜中之战 (PvP)");
        colosseumEnabled = Config.Bind("Arena", "ColosseumEnabled", true, "后台竞技场包含黄金斗兽场 (Colosseum)");
        arenaFreeTicketsOnly = Config.Bind("Arena", "FreeTicketsOnly", true, "仅使用每日免费入场券（关闭后会同时消耗储存/付费入场券）");
        mirrorMultiplier = Config.Bind("Arena", "MirrorMultiplier", 40, new ConfigDescription("镜中之战每场鸡尾酒消耗倍率", new AcceptableValueRange<int>(1, 40)));
        mirrorBattles = Config.Bind("Arena", "MirrorBattles", 1, new ConfigDescription("镜中之战自动战斗次数", new AcceptableValueRange<int>(1, int.MaxValue)));
        colosseumBattles = Config.Bind("Arena", "ColosseumBattles", 1, new ConfigDescription("黄金竞技场自动战斗次数", new AcceptableValueRange<int>(1, int.MaxValue)));
    }

    private DailyHelperSettings ReadSettings() => new()
    {
        PassEnabled = passEnabled.Value,
        ClaimPassMissions = claimPassMissions.Value,
        ClaimPassRewards = claimPassRewards.Value,
        AchievementsEnabled = achievementsEnabled.Value,
        ClaimAchievements = claimAchievements.Value,
        ClaimAchievementLevelRewards = claimAchievementLevelRewards.Value,
        MirrorWarEnabled = mirrorWarEnabled.Value,
        ColosseumEnabled = colosseumEnabled.Value,
        ArenaFreeTicketsOnly = arenaFreeTicketsOnly.Value,
        MirrorMultiplier = mirrorMultiplier.Value,
        MirrorBattles = mirrorBattles.Value,
        ColosseumBattles = colosseumBattles.Value,
    };

    private void SaveSettings(DailyHelperSettings settings)
    {
        passEnabled.Value = settings.PassEnabled;
        claimPassMissions.Value = settings.ClaimPassMissions;
        claimPassRewards.Value = settings.ClaimPassRewards;
        achievementsEnabled.Value = settings.AchievementsEnabled;
        claimAchievements.Value = settings.ClaimAchievements;
        claimAchievementLevelRewards.Value = settings.ClaimAchievementLevelRewards;
        mirrorWarEnabled.Value = settings.MirrorWarEnabled;
        colosseumEnabled.Value = settings.ColosseumEnabled;
        arenaFreeTicketsOnly.Value = settings.ArenaFreeTicketsOnly;
        mirrorMultiplier.Value = settings.MirrorMultiplier;
        mirrorBattles.Value = settings.MirrorBattles;
        colosseumBattles.Value = settings.ColosseumBattles;
        Config.Save();
    }

    private static void DailyCreatePostfix(DailySettlementUI __instance)
        => instance?.injector?.OnUiCreatedOrActivated(__instance);

    private static void DailySetActivePostfix(DailySettlementUI __instance, bool __0)
    {
        if (__0) instance?.injector?.OnUiCreatedOrActivated(__instance);
    }

    private static void DailySetSettlementPostfix(DailySettlementUI __instance)
        => instance?.injector?.OnNativeSetDailySettlement(__instance);

    private static void DailySwitchTabPrefix(DailySettlementUI __instance, object __0)
        => instance?.injector?.OnNativeSwitchTab(__instance, __0);

    private static bool DailyOnClickPrefix(DailySettlementUI __instance, GameObject __0)
    {
        var plugin = instance;
        if (plugin?.injector == null) return true;
        return !plugin.injector.HandleClick(__instance, __0);
    }

    private void OnDestroy()
    {
        harmony.UnpatchSelf();
        if (instance == this) instance = null;
    }

    private void OnGUI()
    {
        if (Time.unscaledTime >= noticeUntil || string.IsNullOrEmpty(notice)) return;
        var rect = new Rect(Math.Max(12, (Screen.width - 560) / 2), Screen.height - 92, Math.Min(560, Screen.width - 24), 48);
        GUI.Box(rect, notice);
    }

    internal void Notify(string message)
    {
        Logger.LogInfo(message);
        notice = message;
        noticeUntil = Time.unscaledTime + 6f;
    }
}
