using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Reflection;
using Proto.Design.common;
using Proto.Net;

namespace BD2DailyHelper;

internal sealed class TalkChoice
{
    internal int Id;
    internal int Character;
    internal string Name = "";
    internal string Outfit = "";
    internal string Reason = "";
    internal int Level;
    internal string Caption => $"{Name}   好感度 Lv.{Level}";
}

internal sealed partial class GameBridge
{
    private FieldInfo? talkHistory;
    private MethodInfo roster = null!, byCostume = null!, owned = null!, friendshipInfo = null!;
    private MethodInfo quick = null!, allowed = null!, friendship = null!, costume = null!, character = null!, localize = null!;

    private void ResolveTalk(Type[] types)
    {
        var manager = types.Single(t => t.GetFields(AnyStatic)
            .Any(f => f.FieldType == typeof(Dictionary<int, CounselingDBInfo>)) &&
            t.GetMethods(AnyStatic).Any(m => m.ReturnType == typeof(CounselingDBInfo)));
        quick = FindMethodConstructing(manager, typeof(FriendshipCounselingRequest), 3);
        var methods = typeof(FriendshipManageUI).GetMethods(AnyInstance | BindingFlags.DeclaredOnly);
        var calls = ReadCalledMethods(methods.Single(m => m.Name == "SelectCostumeItem" && m.GetParameters().Length == 3)).ToList();
        MethodInfo Getter(Type type) => calls.First(m => m.IsStatic && m.ReturnType == type &&
            m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(int));
        friendship = Getter(typeof(FriendshipCostumeTable));
        costume = Getter(typeof(CostumeTable));
        character = Getter(typeof(CharTable));
        localize = calls.SkipWhile(m => m.Name != "get_CharNameTextId").Skip(1).First();
        if (!localize.IsStatic || localize.ReturnType != typeof(string)) throw new MissingMethodException("Character name");
        // Use the same eligibility check as the game's quick counseling button.
        allowed = calls.Last(m => m.DeclaringType == manager && m.ReturnType == typeof(bool)
            && m.GetParameters().Length == 2 && m.GetParameters()[1].ParameterType.IsByRef);
        var unlock = ReadCalledMethods(allowed).First(m => m.DeclaringType == manager);
        if (!ReadCalledMethods(unlock).Any(m => m.Name == "get_QuickCounselingUnlockCount"))
            throw new MissingMethodException("Quick counseling eligibility");
        var ui = typeof(FriendshipManageUI).BaseType!;
        var init = ui.GetMethod("Init", AnyInstance, null, Type.EmptyTypes, null)!;
        roster = ReadCalledMethods(init).Single(m => m.IsStatic && m.ReturnType == typeof(List<int>));
        byCostume = friendship.DeclaringType!.GetMethods(AnyStatic).Single(m =>
            m.ReturnType == typeof(FriendshipCostumeTable) && m != friendship && m.GetParameters().Length == 1);
        owned = ReadCalledMethods(ui.GetMethod("HasCostumeByCostumeId", AnyInstance)!)
            .Single(m => m.ReturnType == typeof(CostumeDBInfo));
        friendshipInfo = manager.GetMethods(AnyStatic).Single(m => m.ReturnType == typeof(FriendshipDBInfo));
        talkHistory = manager.GetFields(AnyStatic).Single(f => f.FieldType == typeof(Dictionary<int, CounselingDBInfo>));
    }

    private Dictionary<int, CounselingDBInfo>? History =>
        talkHistory?.GetValue(null) as Dictionary<int, CounselingDBInfo>;

    private bool CanTalk(int id) => (bool)allowed.Invoke(null, new object?[] { id, null })!;

    internal List<TalkChoice> TalkRoster()
    {
        var result = new List<TalkChoice>();
        var history = History;
        var ids = (List<int>)roster.Invoke(null, null)!;
        var ownershipMode = Enum.ToObject(owned.GetParameters()[1].ParameterType, 0);
        int free = GetUserDbInfo()?.FriendshipApFree ?? 0;
        foreach (int costumeId in ids.Distinct())
        {
            var row = byCostume.Invoke(null, new object[] { costumeId }) as FriendshipCostumeTable;
            if (row == null || row.CostumeId != costumeId) continue;
            int id = row.Id;
            var outfit = costume.Invoke(null, new object[] { costumeId }) as CostumeTable;
            if (outfit == null || outfit.UseUniqueCharId <= 0) continue;
            var ch = character.Invoke(null, new object[] { outfit.UseUniqueCharId }) as CharTable;
            if (ch == null) continue;
            bool has = owned.Invoke(null, new object[] { costumeId, ownershipMode, 0L }) != null;
            var info = friendshipInfo.Invoke(null, new object[] { id }) as FriendshipDBInfo;
            string reason = "";
            if (!has) reason = "未拥有";
            else if (history == null || !history.TryGetValue(id, out var record) || record.CounselingSessionId.Count == 0)
                reason = "未解锁快速谈心";
            else
            {
                object?[] args = { id, null };
                if (!(bool)allowed.Invoke(null, args)!)
                    reason = Convert.ToInt32(args[1]) switch
                    {
                        1 => "今日次数已用完", 2 => "次数不足", 3 => "未解锁快速谈心",
                        4 => "好感度已达上限", _ => "暂不可用"
                    };
                else if (free <= 0) reason = "免费次数不足";
            }
            string Text(int key) => localize.Invoke(null, new object[] { key }) as string ?? "";
            result.Add(new TalkChoice { Id = id, Character = outfit.UseUniqueCharId,
                Level = info?.Level ?? (has ? 1 : 0), Name = Text(ch.CharNameTextId),
                Outfit = Text(outfit.CostumeNameTextId), Reason = reason });
        }
        return result.OrderBy(c => c.Reason.Length != 0).ThenBy(c => c.Reason == "未拥有")
            .ThenBy(c => c.Name).ThenBy(c => c.Outfit).ToList();
    }

    internal bool BeginTalk(int id, Action done)
    {
        var history = History;
        if (history == null || !history.TryGetValue(id, out var info) || info.CounselingSessionId.Count == 0 ||
            GetUserDbInfo()?.FriendshipApFree is not > 0 || !CanTalk(id)) return false;
        var callback = quick.GetParameters()[2].ParameterType;
        var args = callback.GetGenericArguments().Select(t => Expression.Parameter(t)).ToArray();
        var listener = Expression.Lambda(callback, Expression.Invoke(Expression.Constant(done)), args).Compile();
        int session = info.CounselingSessionId[UnityEngine.Random.Range(0, info.CounselingSessionId.Count)];
        quick.Invoke(null, new object[] { id, session, listener });
        return true;
    }
}

internal sealed partial class DailyTaskRunner
{
    internal System.Collections.IEnumerator RunTalks(TalkChoice[] choices, Action<string> progress, Action<string> finish)
    {
        if (IsBusy) yield break;
        IsBusy = true;
        int completed = 0;
        string reason = "";
        try
        {
            foreach (var choice in choices)
            {
                progress($"谈心 {completed + 1}/3 · {choice.Name.Split('\n')[0]}");
                bool done = false;
                try
                {
                    if (!bridge.BeginTalk(choice.Id, () => done = true)) reason = "免费次数不足或角色已不可用";
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex);
                    reason = "谈心未能启动";
                }
                if (reason.Length != 0) break;
                float deadline = UnityEngine.Time.realtimeSinceStartup + NetworkTimeoutSeconds;
                while (!done && UnityEngine.Time.realtimeSinceStartup < deadline) yield return null;
                if (!done) { reason = "响应超时，已停止，请核对游戏记录"; break; }
                completed++;
                yield return new UnityEngine.WaitForSecondsRealtime(StepDelaySeconds);
            }
        }
        finally { IsBusy = false; }
        finish($"谈心已确认 {completed}/3  {reason}");
    }
}
