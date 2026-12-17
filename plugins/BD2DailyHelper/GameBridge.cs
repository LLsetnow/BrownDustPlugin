using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Logging;
using Proto.Design.common;
using Proto.Net;
using UnityEngine;

namespace BD2DailyHelper;

internal sealed partial class GameBridge
{
    private const BindingFlags AnyStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly Dictionary<short, OpCode> OpCodeMap = BuildOpCodeMap();

    // DailySettlementUI members
    internal FieldInfo DailyTabEnumField { get; private set; } = null!;
    internal MethodInfo DailySwitchTabMethod { get; private set; } = null!;
    internal MethodInfo DailySetSettlementUiMethod { get; private set; } = null!;

    // Common data / localization
    internal MethodInfo GetUserDbInfoMethod { get; private set; } = null!;
    internal MethodInfo? GetLocalTextMethod { get; private set; }

    // Pass & EventMission
    internal MethodInfo GetValidPassTablesMethod { get; private set; } = null!;
    internal MethodInfo GetPassTableByIdMethod { get; private set; } = null!;
    internal MethodInfo GetEventMissionGroupByPassIdMethod { get; private set; } = null!;
    internal MethodInfo GetLargestOpenTabIndexMethod { get; private set; } = null!;
    internal MethodInfo HasClaimablePassRewardsMethod { get; private set; } = null!;
    internal MethodInfo HasClaimablePassMissionsMethod { get; private set; } = null!;
    internal MethodInfo SendPassInfoMethod { get; private set; } = null!;
    internal MethodInfo SendEventMissionInfoMethod { get; private set; } = null!;
    internal MethodInfo SendMissionClearMethod { get; private set; } = null!;
    internal MethodInfo SendPassRewardMethod { get; private set; } = null!;
    internal MethodInfo? GetMissionTableByIdMethod { get; private set; }
    internal MethodInfo? RefreshRedDotsMethod { get; private set; }
    internal FieldInfo? EventMissionListField { get; private set; }
    internal Type? MissionClearRewardItemType { get; private set; }

    // Achievement
    internal MethodInfo SendAchievementInfoMethod { get; private set; } = null!;
    internal MethodInfo GetClaimableAchievementsMethod { get; private set; } = null!;
    internal MethodInfo SendAchievementClearMethod { get; private set; } = null!;
    internal MethodInfo SendUserLevelRewardMethod { get; private set; } = null!;

    // BackgroundBattle (Mirror War / Colosseum)
    internal MethodInfo BgIsRunningMethod { get; private set; } = null!;
    internal MethodInfo BgStartBattleMethod { get; private set; } = null!;
    internal MethodInfo BgRequestStatusMethod { get; private set; } = null!;

    internal bool IsReady { get; private set; }

    internal bool TryInitialize(ManualLogSource logger)
    {
        try
        {
            var gameAssembly = typeof(DailySettlementUI).Assembly;
            var candidateTypes = gameAssembly.GetTypes()
                .Where(t => t.Namespace == null || !t.Namespace.StartsWith("Proto.", StringComparison.Ordinal))
                .ToArray();

            ResolveDailySettlement(logger);
            ResolvePassAndMission(candidateTypes, logger);
            ResolveAchievements(candidateTypes, logger);
            ResolveBackgroundBattle(candidateTypes, logger);
            ResolveUserDataAndHelpers(candidateTypes, logger);

            try { ResolveTalk(candidateTypes); logger.LogInfo("Quick counseling ready"); }
            catch (Exception ex) { logger.LogWarning("Quick counseling unavailable: " + ex); }
            IsReady = true;
            logger.LogInfo("GameBridge initialized cleanly via signature/IL resolution.");
            return true;
        }
        catch (Exception ex)
        {
            IsReady = false;
            logger.LogError("GameBridge initialization failed: " + ex);
            return false;
        }
    }

    private void ResolveDailySettlement(ManualLogSource logger)
    {
        var dsType = typeof(DailySettlementUI);
        DailyTabEnumField = dsType.GetFields(AnyInstance)
            .Single(f => f.FieldType.IsEnum && f.FieldType.DeclaringType == dsType);
        DailySwitchTabMethod = dsType.GetMethods(AnyInstance)
            .Single(m => m.ReturnType == typeof(void)
                         && m.GetParameters() is { Length: 1 } ps
                         && ps[0].ParameterType == DailyTabEnumField.FieldType);
        DailySetSettlementUiMethod = dsType.GetMethod("SetDailySettlementUI", AnyInstance)
            ?? throw new MissingMethodException(dsType.FullName, "SetDailySettlementUI");

        foreach (var m in ReadCalledMethods(DailySwitchTabMethod))
        {
            if (m.IsStatic && m.ReturnType == typeof(string)
                && m.GetParameters() is { Length: 1 } ps && ps[0].ParameterType == typeof(int))
            {
                GetLocalTextMethod = m;
                break;
            }
        }
        logger.LogInfo($"DailySettlement resolved: enum={DailyTabEnumField.FieldType.Name}, switch={DailySwitchTabMethod.Name}");
    }

    private void ResolvePassAndMission(Type[] candidateTypes, ManualLogSource logger)
    {
        // 1. PassUI.SetValidPassData -> GetValidPassTables()
        var setValidPass = typeof(PassUI).GetMethod("SetValidPassData", AnyInstance)
            ?? throw new MissingMethodException(nameof(PassUI), "SetValidPassData");
        GetValidPassTablesMethod = ReadCalledMethods(setValidPass)
            .First(m => m.IsStatic && m.GetParameters().Length == 0
                        && m.ReturnType == typeof(List<PassTable>));

        // 2. PassUIBannerLoopScrollItem.UpdateIssue -> GetPassTableById, HasClaimablePassRewards, HasClaimablePassMissions
        var updateIssue = typeof(PassUIBannerLoopScrollItem).GetMethod("UpdateIssue", AnyInstance)
            ?? throw new MissingMethodException(nameof(PassUIBannerLoopScrollItem), "UpdateIssue");
        var issueCalls = ReadCalledMethods(updateIssue).ToArray();

        GetPassTableByIdMethod = issueCalls
            .First(m => m.IsStatic && m.ReturnType == typeof(PassTable)
                        && m.GetParameters() is { Length: 1 } ps && ps[0].ParameterType == typeof(int));

        HasClaimablePassRewardsMethod = issueCalls
            .First(m => m.IsStatic && m.ReturnType == typeof(bool)
                        && m.GetParameters() is { Length: 1 } ps && ps[0].ParameterType == typeof(int));

        HasClaimablePassMissionsMethod = issueCalls
            .First(m => m.IsStatic && m.ReturnType == typeof(bool)
                        && m.GetParameters() is { Length: 2 } ps
                        && ps[0].ParameterType == typeof(int) && ps[1].ParameterType == typeof(bool));

        var passTableHelperType = GetPassTableByIdMethod.DeclaringType!;
        GetEventMissionGroupByPassIdMethod = passTableHelperType.GetMethods(AnyStatic)
            .Single(m => m.ReturnType == typeof(EventMissionGroupTable)
                         && m.GetParameters() is { Length: 1 } ps && ps[0].ParameterType == typeof(int));

        var passManagerType = HasClaimablePassRewardsMethod.DeclaringType!;
        var eventMissionManagerType = HasClaimablePassMissionsMethod.DeclaringType!;

        SendPassInfoMethod = FindMethodConstructing(passManagerType, typeof(PassInfoRequest), 0);
        SendPassRewardMethod = passManagerType.GetMethods(AnyStatic)
            .Single(m => m.ReturnType == typeof(void)
                         && m.GetParameters() is { Length: 5 } ps
                         && ps[0].ParameterType == typeof(int)
                         && ps[1].ParameterType == typeof(int)
                         && ps[2].ParameterType == typeof(Define_PassRewardType)
                         && ps[3].ParameterType == typeof(bool)
                         && ps[4].ParameterType == typeof(Action)
                         && ConstructsType(m, typeof(PassRewardRequest)));

        SendMissionClearMethod = passManagerType.GetMethods(AnyStatic)
            .Single(m => m.ReturnType == typeof(void)
                         && m.GetParameters() is { Length: 9 } ps
                         && ps[0].ParameterType == typeof(int)
                         && ps[3].ParameterType == typeof(long)
                         && ps[4].ParameterType == typeof(bool)
                         && ps[6].ParameterType.IsGenericType
                         && ps[6].ParameterType.GetGenericTypeDefinition() == typeof(Action<>)
                         && ConstructsType(m, typeof(MissionClearRequest)));

        var callbackParamType = SendMissionClearMethod.GetParameters()[6].ParameterType;
        var listType = callbackParamType.GetGenericArguments()[0];
        if (listType.IsGenericType && listType.GetGenericTypeDefinition() == typeof(List<>))
            MissionClearRewardItemType = listType.GetGenericArguments()[0];

        SendEventMissionInfoMethod = eventMissionManagerType.GetMethods(AnyStatic)
            .Single(m => m.ReturnType == typeof(void)
                         && m.GetParameters() is { Length: 2 } ps
                         && ps[0].ParameterType == typeof(Action)
                         && ps[1].ParameterType == typeof(bool)
                         && ConstructsType(m, typeof(EventMissionInfoRequest)));

        EventMissionListField = eventMissionManagerType.GetFields(AnyStatic)
            .FirstOrDefault(f => f.FieldType == typeof(List<EventMissionDBInfo>));

        // From PassRootUI's AllRecv coroutine MoveNext, extract GetLargestOpenTabIndex & RefreshRedDots
        var passRootCoroMoveNext = typeof(PassRootUI).GetNestedTypes(AnyInstance)
            .Where(nt => typeof(IEnumerator).IsAssignableFrom(nt))
            .Select(nt => nt.GetMethod("MoveNext", AnyInstance))
            .First(m => m != null && ReadCalledMethods(m).Any(cm => cm == SendPassRewardMethod));

        var coroCalls = ReadCalledMethods(passRootCoroMoveNext!).ToArray();
        GetLargestOpenTabIndexMethod = coroCalls
            .First(m => m.IsStatic && m.DeclaringType == eventMissionManagerType
                        && m.ReturnType == typeof(int)
                        && m.GetParameters() is { Length: 1 } ps
                        && ps[0].ParameterType == typeof(EventMissionGroupTable));

        RefreshRedDotsMethod = coroCalls
            .LastOrDefault(m => m.IsStatic && m.ReturnType == typeof(void) && m.GetParameters().Length == 0);

        // Locate MissionTable lookup (int -> MissionTable) used inside EventMissionManager
        foreach (var m in eventMissionManagerType.GetMethods(AnyStatic))
        {
            var found = ReadCalledMethods(m).FirstOrDefault(cm =>
                cm.IsStatic && cm.ReturnType == typeof(MissionTable)
                && cm.GetParameters() is { Length: 1 } ps && ps[0].ParameterType == typeof(int));
            if (found != null)
            {
                GetMissionTableByIdMethod = found;
                break;
            }
        }

        logger.LogInfo($"Pass/Mission resolved: PassMgr={passManagerType.Name}, EventMissionMgr={eventMissionManagerType.Name}");
    }

    private void ResolveAchievements(Type[] candidateTypes, ManualLogSource logger)
    {
        var achClearMethod = candidateTypes
            .SelectMany(t => t.GetMethods(AnyStatic))
            .Single(m => m.ReturnType == typeof(void)
                         && m.GetParameters() is { Length: 3 } ps
                         && ps[0].ParameterType == typeof(List<AchievementClearInfo>)
                         && ps[1].ParameterType == typeof(int)
                         && ps[2].ParameterType == typeof(Action)
                         && ConstructsType(m, typeof(AchievementClearRequest)));

        var achManagerType = achClearMethod.DeclaringType!;
        SendAchievementClearMethod = achClearMethod;
        SendAchievementInfoMethod = achManagerType.GetMethods(AnyStatic)
            .Single(m => m.ReturnType == typeof(void)
                         && m.GetParameters() is { Length: 2 } ps
                         && ps[0].ParameterType == typeof(bool)
                         && ps[1].ParameterType == typeof(Action)
                         && ConstructsType(m, typeof(AchievementInfoRequest)));
        GetClaimableAchievementsMethod = achManagerType.GetMethods(AnyStatic)
            .Single(m => m.ReturnType == typeof(List<AchievementClearInfo>)
                         && m.GetParameters() is { Length: 1 } ps
                         && ps[0].ParameterType == typeof(int));

        SendUserLevelRewardMethod = candidateTypes
            .SelectMany(t => t.GetMethods(AnyStatic))
            .Single(m => m.ReturnType == typeof(void)
                         && m.GetParameters() is { Length: 1 } ps
                         && ps[0].ParameterType == typeof(List<int>)
                         && ConstructsType(m, typeof(UserLevelRewardRequest)));

        logger.LogInfo($"Achievement resolved: AchMgr={achManagerType.Name}, UserLevelReward={SendUserLevelRewardMethod.DeclaringType!.Name}");
    }

    private void ResolveBackgroundBattle(Type[] candidateTypes, ManualLogSource logger)
    {
        BgRequestStatusMethod = candidateTypes
            .SelectMany(t => t.GetMethods(AnyStatic))
            .Single(m => m.ReturnType == typeof(void)
                         && m.GetParameters() is { Length: 3 } ps
                         && ps[0].ParameterType == typeof(Define_BattleModeType)
                         && ps[1].ParameterType.IsGenericType
                         && ps[1].ParameterType.GetGenericTypeDefinition() == typeof(Action<,>)
                         && ps[1].ParameterType.GetGenericArguments()[0] == typeof(BackgroundBattleStatusResponse)
                         && ps[2].ParameterType == typeof(Action<int, int>)
                         && ConstructsType(m, typeof(BackgroundBattleStatusRequest)));

        var dataMgrType = BgRequestStatusMethod.DeclaringType!;
        var bgRunDataMethod = FindMethodConstructing(dataMgrType, typeof(BackgroundBattleRunRequest), 5);

        BgStartBattleMethod = candidateTypes
            .SelectMany(t => t.GetMethods(AnyStatic))
            .Single(m => m.ReturnType == typeof(bool)
                         && m.GetParameters() is { Length: 5 } ps
                         && ps[0].ParameterType == typeof(Define_BattleModeType)
                         && ps[1].ParameterType == typeof(int)
                         && ps[2].ParameterType == typeof(int)
                         && ps[3].ParameterType == typeof(Action)
                         && ps[4].ParameterType == typeof(Action<int, int>)
                         && ReadCalledMethods(m).Any(cm => cm == bgRunDataMethod));

        var bgMgrType = BgStartBattleMethod.DeclaringType!;
        var bgCancelMethod = bgMgrType.GetMethods(AnyStatic)
            .Single(m => m.ReturnType == typeof(bool)
                         && m.GetParameters() is { Length: 3 } ps
                         && ps[0].ParameterType == typeof(Define_BattleModeType)
                         && ps[1].ParameterType == typeof(Action<BackgroundBattleCancelResponse>)
                         && ps[2].ParameterType == typeof(Action<int, int>));

        BgIsRunningMethod = ReadCalledMethods(bgCancelMethod)
            .First(m => m.IsStatic && m.DeclaringType == bgMgrType
                        && m.ReturnType == typeof(bool)
                        && m.GetParameters() is { Length: 1 } ps
                        && ps[0].ParameterType == typeof(Define_BattleModeType));

        logger.LogInfo($"BackgroundBattle resolved: BgMgr={bgMgrType.Name}, DataMgr={dataMgrType.Name}");
    }

    private void ResolveUserDataAndHelpers(Type[] candidateTypes, ManualLogSource logger)
    {
        var dataMgrType = BgRequestStatusMethod.DeclaringType!;
        GetUserDbInfoMethod = dataMgrType.GetMethods(AnyStatic)
            .Single(m => m.ReturnType == typeof(UserDBInfo) && m.GetParameters().Length == 0);
        logger.LogInfo($"UserData resolved: {dataMgrType.Name}.{GetUserDbInfoMethod.Name}");
    }

    // ---- Typed wrappers ----

    internal UserDBInfo? GetUserDbInfo() => GetUserDbInfoMethod.Invoke(null, null) as UserDBInfo;

    internal string GetLocalText(int textId, string fallback)
    {
        if (textId <= 0 || GetLocalTextMethod == null) return fallback;
        try
        {
            var s = GetLocalTextMethod.Invoke(null, new object[] { textId }) as string;
            return string.IsNullOrEmpty(s) ? fallback : s;
        }
        catch
        {
            return fallback;
        }
    }

    internal PvpDefaultTable? GetPvpDefaultTable()
    {
        try
        {
            var prop = typeof(RawDataManager).BaseType?.GetProperty("Instance", AnyStatic);
            var rdm = prop?.GetValue(null) as RawDataManager;
            return rdm != null ? rdm.GetPvpDefaultTable() : null;
        }
        catch
        {
            return null;
        }
    }

    internal List<PassTable> GetValidPassTables()
        => GetValidPassTablesMethod.Invoke(null, null) as List<PassTable> ?? new List<PassTable>();

    internal PassTable? GetPassTableById(int passId)
        => GetPassTableByIdMethod.Invoke(null, new object[] { passId }) as PassTable;

    internal EventMissionGroupTable? GetEventMissionGroupByPassId(int passId)
        => GetEventMissionGroupByPassIdMethod.Invoke(null, new object[] { passId }) as EventMissionGroupTable;

    internal int GetLargestOpenTabIndex(EventMissionGroupTable groupTable)
        => (int)GetLargestOpenTabIndexMethod.Invoke(null, new object[] { groupTable })!;

    internal bool HasClaimablePassRewards(int passId)
        => (bool)HasClaimablePassRewardsMethod.Invoke(null, new object[] { passId })!;

    internal bool HasClaimablePassMissions(int passId)
        => (bool)HasClaimablePassMissionsMethod.Invoke(null, new object[] { passId, false })!;

    internal List<EventMissionDBInfo> GetEventMissionDbList()
        => EventMissionListField?.GetValue(null) as List<EventMissionDBInfo> ?? new List<EventMissionDBInfo>();

    internal MissionTable? GetMissionTableById(int missionId)
    {
        if (GetMissionTableByIdMethod == null) return null;
        try { return GetMissionTableByIdMethod.Invoke(null, new object[] { missionId }) as MissionTable; }
        catch { return null; }
    }

    internal void SendPassInfo() => SendPassInfoMethod.Invoke(null, null);

    internal void SendEventMissionInfo(Action onDone)
        => SendEventMissionInfoMethod.Invoke(null, new object[] { onDone, false });

    internal void SendMissionClearAllForGroup(int groupId, long eventId, int tabIdx, Action onDone)
    {
        Delegate? typedCallback = null;
        var callbackParamType = SendMissionClearMethod.GetParameters()[6].ParameterType;
        var listParam = Expression.Parameter(callbackParamType.GetGenericArguments()[0], "_");
        var callAction = Expression.Invoke(Expression.Constant(onDone));
        typedCallback = Expression.Lambda(callbackParamType, callAction, listParam).Compile();

        // groupType = 2 (Event/Pass mission)
        SendMissionClearMethod.Invoke(null, new object?[]
        {
            groupId, 0, 2, eventId, true, tabIdx, typedCallback, false, true
        });
    }

    internal void SendPassRewardAll(int passId, Action onDone)
        => SendPassRewardMethod.Invoke(null, new object[] { passId, 0, Define_PassRewardType.SprBasic, true, onDone });

    internal void RefreshRedDots()
    {
        try { RefreshRedDotsMethod?.Invoke(null, null); }
        catch { /* best effort */ }
    }

    internal void SendAchievementInfo(Action onDone)
        => SendAchievementInfoMethod.Invoke(null, new object[] { false, onDone });

    internal List<AchievementClearInfo> GetClaimableAchievements(int contentsGroup)
        => GetClaimableAchievementsMethod.Invoke(null, new object[] { contentsGroup }) as List<AchievementClearInfo>
           ?? new List<AchievementClearInfo>();

    internal void SendAchievementClear(List<AchievementClearInfo> list, int contentsGroup, Action onDone)
        => SendAchievementClearMethod.Invoke(null, new object[] { list, contentsGroup, onDone });

    internal void SendUserLevelReward(List<int> ids)
        => SendUserLevelRewardMethod.Invoke(null, new object[] { ids });

    internal bool IsBackgroundBattleRunning(Define_BattleModeType mode)
        => (bool)BgIsRunningMethod.Invoke(null, new object[] { mode })!;

    internal bool StartBackgroundBattle(Define_BattleModeType mode, int battleCount, int boostCount, Action onSuccess, Action<int, int> onError)
        => (bool)BgStartBattleMethod.Invoke(null, new object[] { mode, battleCount, boostCount, onSuccess, onError })!;

    internal void RequestBackgroundBattleStatus(
        Define_BattleModeType mode,
        Action<BackgroundBattleStatusResponse> onSuccess,
        Action<int, int> onError)
    {
        var actionType = BgRequestStatusMethod.GetParameters()[1].ParameterType;
        var args = actionType.GetGenericArguments();
        var pResp = Expression.Parameter(args[0], "resp");
        var pList = Expression.Parameter(args[1], "_");
        var invoke = Expression.Invoke(Expression.Constant(onSuccess), pResp);
        var typedDelegate = Expression.Lambda(actionType, invoke, pResp, pList).Compile();
        BgRequestStatusMethod.Invoke(null, new object[] { mode, typedDelegate, onError });
    }

    // ---- IL inspection helpers ----

    private static MethodInfo FindMethodConstructing(Type type, Type constructedType, int paramCount)
    {
        return type.GetMethods(AnyStatic)
            .Single(m => m.GetParameters().Length == paramCount && ConstructsType(m, constructedType));
    }

    private static bool ConstructsType(MethodInfo method, Type targetType)
    {
        foreach (var member in ReadIlMemberRefs(method, wantNewObj: true))
        {
            if (member is ConstructorInfo ci && ci.DeclaringType == targetType)
                return true;
        }
        return false;
    }

    private static IEnumerable<MethodInfo> ReadCalledMethods(MethodInfo method)
    {
        foreach (var member in ReadIlMemberRefs(method, wantNewObj: false))
        {
            if (member is MethodInfo mi)
                yield return mi;
        }
    }

    private static IEnumerable<MethodBase> ReadIlMemberRefs(MethodInfo method, bool wantNewObj)
    {
        var body = method.GetMethodBody();
        if (body == null) yield break;
        var il = body.GetILAsByteArray();
        if (il == null || il.Length == 0) yield break;

        var typeArgs = method.DeclaringType?.IsGenericType == true ? method.DeclaringType.GetGenericArguments() : Type.EmptyTypes;
        var methodArgs = method.IsGenericMethod ? method.GetGenericArguments() : Type.EmptyTypes;
        var module = method.Module;

        int i = 0;
        while (i < il.Length)
        {
            short code = il[i++];
            if (code == 0xFE && i < il.Length)
                code = (short)((code << 8) | il[i++]);

            if (!OpCodeMap.TryGetValue(code, out var op))
                yield break;

            int operandSize = GetOperandSize(op.OperandType, il, i);
            bool match = wantNewObj
                ? op == OpCodes.Newobj
                : (op == OpCodes.Call || op == OpCodes.Callvirt);

            if (match && i + 4 <= il.Length)
            {
                int token = BitConverter.ToInt32(il, i);
                MethodBase? resolved = null;
                try { resolved = module.ResolveMethod(token, typeArgs, methodArgs); }
                catch { /* ignore unresolvable generic/foreign tokens */ }
                if (resolved != null) yield return resolved;
            }

            i += operandSize;
        }
    }

    private static int GetOperandSize(OperandType operandType, byte[] il, int offset)
    {
        switch (operandType)
        {
            case OperandType.InlineNone:
                return 0;
            case OperandType.ShortInlineBrTarget:
            case OperandType.ShortInlineI:
            case OperandType.ShortInlineVar:
                return 1;
            case OperandType.InlineVar:
                return 2;
            case OperandType.InlineBrTarget:
            case OperandType.InlineField:
            case OperandType.InlineI:
            case OperandType.InlineMethod:
            case OperandType.InlineSig:
            case OperandType.InlineString:
            case OperandType.InlineTok:
            case OperandType.InlineType:
            case OperandType.ShortInlineR:
                return 4;
            case OperandType.InlineI8:
            case OperandType.InlineR:
                return 8;
            case OperandType.InlineSwitch:
                if (offset + 4 > il.Length) return il.Length - offset;
                int count = BitConverter.ToInt32(il, offset);
                return 4 + Math.Max(0, count) * 4;
            default:
                return 0;
        }
    }

    private static Dictionary<short, OpCode> BuildOpCodeMap()
    {
        var map = new Dictionary<short, OpCode>();
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            if (field.GetValue(null) is OpCode op)
                map[op.Value] = op;
        }
        return map;
    }
}
