using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using HarmonyLib;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using Proto.Design.common;
using Proto.Net;
using UnityEngine;

namespace BD2CostumeSkins;

[BepInPlugin("local.bd2.costume-skins", "BD2 Costume Skins", "0.2.3")]
public sealed class Plugin : BaseUnityPlugin
{
    private static Plugin? instance;
    private readonly Harmony harmony = new Harmony("local.bd2.costume-skins");
    private SkinSettings settings = new SkinSettings();
    private readonly HashSet<int> validDesigns = new HashSet<int>();
    private Func<int, PrestigeSkinDBInfo> skinLookup = null!;
    private Func<int, PrestigeSkinTable>? prestigeTableLookup;
    private Func<int, CostumeTable>? costumeTableLookup;
    private readonly HashSet<int> nativeLogged = new HashSet<int>();
    private bool lookupWarning;

    private bool Owns(int target)
    {
        var skin = skinLookup(target);
        if (skin == null || skin.CostumeDesignId != target) return false;
        if (nativeLogged.Add(target)) Logger.LogInfo($"Owned skin {target:D6}: using native UI and design.");
        return true;
    }

    private bool UseLocal(CostumeDBInfo db)
    {
        try { return settings.UseLocal(db.Id, db.DesignId, Owns); }
        catch (Exception ex) {
            if (!lookupWarning) Logger.LogWarning("Skin inventory unavailable, using native UI: " + ex.GetType().Name);
            lookupWarning = true;
            return false;
        }
    }

    private MethodInfo designLookup = null!;
    private static readonly FieldInfo SkinButton = AccessTools.Field(typeof(CostumeListLoopScrollItem), "_btnSkinCange");
    private static readonly FieldInfo CostumeData = typeof(CostumeListLoopScrollItem).GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
        .Single(f => f.FieldType == typeof(CostumeDBInfo));
    private static readonly FieldInfo CharacterData = typeof(CharUI).GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
        .Single(f => f.FieldType == typeof(CharDBInfo));
    private static readonly JsonSerializerSettings JsonOptions = new JsonSerializerSettings {
        ContractResolver = new CamelCasePropertyNamesContractResolver(), Formatting = Formatting.Indented
    };
    private string settingsPath = "";
    private string lastContents = "";
    private float nextPoll;
    private bool refreshPending;
    private float noticeUntil;
    private string notice = "";
    private bool hooksReady;
    private bool lobbyAnimationHooksReady;
    private Type? lobbyTabEnum;
    private MethodInfo? lobbyListLookup;
    private FieldInfo? lobbyItemDataField;
    private FieldInfo? lobbyObjCodeField;
    private int lobbyObjCostumeCode;
    private FieldInfo? lobbySlotTypeField;
    private int lobbySlotMovieCode;
    private FieldInfo? lobbyDesignIdField;
    private readonly HashSet<string> lobbyAnimationLogged = new HashSet<string>();
    private readonly HashSet<string> lobbyAnimationSkipped = new HashSet<string>();

    private void Awake()
    {
        instance = this;
        settingsPath = Path.Combine(Paths.PluginPath, "BD2CostumeSkins", "settings.json");
        try {
            var types = typeof(CostumeDBInfo).Assembly.GetTypes();
            var staticLookups = types
                .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                .Where(m => m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(int))
                .ToArray();
            var lookup = staticLookups.Single(m => m.ReturnType == typeof(PrestigeSkinDBInfo));
            skinLookup = (Func<int, PrestigeSkinDBInfo>)Delegate.CreateDelegate(typeof(Func<int, PrestigeSkinDBInfo>), lookup);
            var prestigeLookupMethod = staticLookups.Single(m => m.ReturnType == typeof(PrestigeSkinTable));
            prestigeTableLookup = (Func<int, PrestigeSkinTable>)Delegate.CreateDelegate(typeof(Func<int, PrestigeSkinTable>), prestigeLookupMethod);
            var costumeLookupMethod = staticLookups.Single(m => m.ReturnType == typeof(CostumeTable));
            costumeTableLookup = (Func<int, CostumeTable>)Delegate.CreateDelegate(typeof(Func<int, CostumeTable>), costumeLookupMethod);
            var candidates = types
                .SelectMany(t => t.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                .Where(m => m.ReturnType == typeof(CostumeDesignTable) && m.GetParameters().Length == 1).ToArray();
            var dbLookup = candidates.Single(m => m.GetParameters()[0].ParameterType == typeof(CostumeDBInfo));
            designLookup = candidates.Single(m => m.DeclaringType == dbLookup.DeclaringType && m.Name == dbLookup.Name
                && m.GetParameters()[0].ParameterType == typeof(int));
            if (SkinButton == null) throw new MissingFieldException("CostumeListLoopScrollItem._btnSkinCange");
            Reload();
            harmony.Patch(AccessTools.Method(typeof(CostumeDBInfo), "get_CostumeDesignId"),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(DesignIdPostfix)));
            harmony.Patch(AccessTools.Method(typeof(CostumeListLoopScrollItem), "SetActiveSelected"),
                postfix: new HarmonyMethod(typeof(Plugin), nameof(SelectedPostfix)));
            harmony.Patch(AccessTools.Method(typeof(CostumeListLoopScrollItem), "OnClickItem"),
                prefix: new HarmonyMethod(typeof(Plugin), nameof(ClickPrefix)));
            // This one viewer callback reads the serialized Id/DesignId instead of CostumeDesignId.
            var viewer = typeof(CharCostumeUI).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .Single(m => m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType == typeof(CutsceneViewerUI));
            harmony.Patch(viewer, transpiler: new HarmonyMethod(typeof(Plugin), nameof(ViewerTranspiler)));
            var setSlot = AccessTools.Method(typeof(CostumeSlotSetting), nameof(CostumeSlotSetting.SetSlot))
                ?? throw new MissingMethodException("CostumeSlotSetting.SetSlot");
            harmony.Patch(setSlot, transpiler: new HarmonyMethod(typeof(Plugin), nameof(SlotTranspiler)));
            hooksReady = true;
            Logger.LogInfo("Skin hooks ready: native Skin button, illustration/background, SD model, inventory slot and skill viewer. Version " + Info.Metadata.Version);
            TryInstallLobbyAnimationHooks();
        } catch (Exception ex) {
            harmony.UnpatchSelf(); settings = new SkinSettings();
            Logger.LogError("Skin plugin disabled; native character UI preserved: " + ex);
        }
    }

    // LobbySettingUI builds its "CostumeMovie" (skill cutscene) list from the
    // costume's base CostumeDesignTable via CostumeDBInfo.Id, not via the
    // CostumeDesignId getter that the rest of this plugin patches. Remap those
    // list entries to the selected target design so the existing preview and
    // the saved lobby slot both resolve the premium animation.
    private void TryInstallLobbyAnimationHooks()
    {
        try {
            lobbyTabEnum = typeof(LobbySettingUI).GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
                .Single(t => t.IsEnum && Enum.GetNames(t).Contains("CostumeMovie"));
            lobbyListLookup = typeof(LobbySettingUI).GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Single(m => {
                    var ps = m.GetParameters();
                    return ps.Length == 1 && ps[0].ParameterType == lobbyTabEnum
                        && m.ReturnType.IsGenericType && m.ReturnType.GetGenericTypeDefinition() == typeof(List<>);
                });
            var rowType = lobbyListLookup.ReturnType.GetGenericArguments()[0];
            lobbyItemDataField = rowType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Single(f => !f.FieldType.IsValueType && f.FieldType != typeof(string));
            var dataType = lobbyItemDataField.FieldType;
            var dataFields = dataType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            lobbyObjCodeField = dataFields.Single(f => f.FieldType.IsEnum && Enum.GetNames(f.FieldType).Contains("Costume") && Enum.GetNames(f.FieldType).Contains("LobbyDeco"));
            lobbyObjCostumeCode = Convert.ToInt32(Enum.Parse(lobbyObjCodeField.FieldType, "Costume"));
            lobbySlotTypeField = dataFields.Single(f => f.FieldType.IsEnum && Enum.GetNames(f.FieldType).Contains("Movie") && Enum.GetNames(f.FieldType).Contains("Illust"));
            lobbySlotMovieCode = Convert.ToInt32(Enum.Parse(lobbySlotTypeField.FieldType, "Movie"));
            // Both 2.42.10 movie builders store CostumeDesignTable.Id in this Int32 field. Keep
            // the 2.41 and 2.40 field names for older clients.
            lobbyDesignIdField = dataFields.FirstOrDefault(f => f.FieldType == typeof(int) && f.Name == "ὪὤὪὧὫὢὤὤὪὧὦ")
                ?? dataFields.FirstOrDefault(f => f.Name == "ὤὧὧὡὧὡὬὤὪὮὬ")
                ?? dataFields.FirstOrDefault(f => f.Name == "ὯὬὪὡὩὠὦὥὧὦὮ")
                ?? throw new MissingFieldException("LobbySettingUI design id field");

            var init = AccessTools.Method(typeof(LobbySettingUI), "Init");
            if (init == null) throw new MissingMethodException("LobbySettingUI.Init");
            harmony.Patch(init, postfix: new HarmonyMethod(typeof(Plugin), nameof(LobbyAnimationPostfix)));
            // This private builder is called by Init before the tab caches are
            // populated. Patching both is harmless: the remap is idempotent.
            foreach (var buildName in new[] { "ὩὦὯὡὨὧὩὠὨὩὨ", "ὬὦὣὪὫὧὯὢὭὥὨ", "ὤὦὫὣὠὢὢὪὢὦὪ" }) {
                var build = typeof(LobbySettingUI).GetMethod(buildName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
                if (build == null) continue;
                harmony.Patch(build, postfix: new HarmonyMethod(typeof(Plugin), nameof(LobbyAnimationPostfix)));
                break;
            }
            lobbyAnimationHooksReady = true;
            Logger.LogInfo("Lobby skill animation hook ready: costume skill cutscenes follow the selected mapping.");
        } catch (Exception ex) {
            lobbyAnimationHooksReady = false;
            Logger.LogWarning("Lobby skill animation hook unavailable: " + ex.GetBaseException().Message);
        }
    }

    private static void LobbyAnimationPostfix(LobbySettingUI __instance)
    {
        instance?.MapLobbySkillAnimations(__instance);
    }

    private void MapLobbySkillAnimations(LobbySettingUI ui)
    {
        if (!lobbyAnimationHooksReady || lobbyTabEnum == null || lobbyListLookup == null
            || lobbyItemDataField == null || lobbyObjCodeField == null || lobbySlotTypeField == null
            || lobbyDesignIdField == null) return;
        try {
            var list = lobbyListLookup.Invoke(ui, new object[] { Enum.Parse(lobbyTabEnum, "CostumeMovie") }) as IList;
            if (list == null) return;
            // Record what the native list already contains before changing it.
            // An owned target skin has its own native row already; remapping a
            // source row to that same design would create two identical icons.
            var existingDesigns = new HashSet<int>();
            foreach (var row in list) {
                if (row == null) continue;
                var data = lobbyItemDataField.GetValue(row);
                if (data == null) continue;
                if (!Equals(lobbyObjCodeField.GetValue(data), Enum.ToObject(lobbyObjCodeField.FieldType, lobbyObjCostumeCode))) continue;
                if (!Equals(lobbySlotTypeField.GetValue(data), Enum.ToObject(lobbySlotTypeField.FieldType, lobbySlotMovieCode))) continue;
                existingDesigns.Add((int)lobbyDesignIdField.GetValue(data)!);
            }
            foreach (var row in list) {
                if (row == null) continue;
                var data = lobbyItemDataField.GetValue(row);
                if (data == null) continue;
                if (!Equals(lobbyObjCodeField.GetValue(data), Enum.ToObject(lobbyObjCodeField.FieldType, lobbyObjCostumeCode))) continue;
                if (!Equals(lobbySlotTypeField.GetValue(data), Enum.ToObject(lobbySlotTypeField.FieldType, lobbySlotMovieCode))) continue;
                var source = (int)lobbyDesignIdField.GetValue(data)!;
                var targetText = settings.ResolveLobbyAnimationTarget(source, Owns);
                if (string.IsNullOrEmpty(targetText) || !int.TryParse(targetText, out var target) || target == source) continue;
                if (!DesignExists(target)) continue;
                if (existingDesigns.Contains(target)) {
                    if (lobbyAnimationSkipped.Add(source.ToString("D6") + "->" + target.ToString("D6")))
                        Logger.LogInfo($"Lobby skill animation {source:D6} -> {target:D6} skipped: target already in the native list");
                    continue;
                }
                lobbyDesignIdField.SetValue(data, target);
                existingDesigns.Add(target);
                if (lobbyAnimationLogged.Add(source.ToString("D6") + "->" + target.ToString("D6")))
                    Logger.LogInfo($"Lobby skill animation {source:D6} -> {target:D6}");
            }
        } catch (Exception ex) {
            Logger.LogWarning("Lobby skill animation map skipped: " + ex.GetBaseException().Message);
        }
    }

    private void OnDestroy() { harmony.UnpatchSelf(); if (instance == this) instance = null; }

    private bool DesignExists(int id)
    {
        if (validDesigns.Contains(id)) return true;
        var row = designLookup.Invoke(null, new object[] { id }) as CostumeDesignTable;
        if (row == null || row.Id != id || string.IsNullOrEmpty(row.IllustName)) return false;
        validDesigns.Add(id);
        Logger.LogInfo($"Resolved design {id:D6}: illust={row.IllustName}, cutscene={row.SkillTimelineName}, SD={row.PrefabName}");
        return true;
    }

    private static void DesignIdPostfix(CostumeDBInfo __instance, ref int __result)
    {
        var plugin = instance;
        if (plugin == null || !plugin.UseLocal(__instance)) return;
        var chosen = plugin.settings.Resolve(__instance.Id, __result);
        if (chosen == __result) return;
        try { if (plugin.DesignExists(chosen)) __result = chosen; }
        catch { /* Tables may not be loaded during login. Preserve the native design. */ }
    }

    private static void SelectedPostfix(CostumeListLoopScrollItem __instance, bool __0)
    {
        var plugin = instance;
        var db = CostumeData.GetValue(__instance) as CostumeDBInfo;
        if (plugin == null || db == null || !plugin.UseLocal(db)) return;
        var button = SkinButton.GetValue(__instance) as GameObject;
        if (button != null) button.SetActive(__0);
    }

    private static bool ClickPrefix(CostumeListLoopScrollItem __instance, GameObject __0)
    {
        var plugin = instance;
        var db = CostumeData.GetValue(__instance) as CostumeDBInfo;
        if (plugin == null || db == null || !plugin.UseLocal(db)) return true;
        var button = SkinButton.GetValue(__instance) as GameObject;
        if (button == null || __0 == null || (__0 != button && !__0.transform.IsChildOf(button.transform))) return true;
        try {
            // Reload before writing, so edits saved by ModManager cannot be overwritten by an old snapshot.
            plugin.Reload();
            if (!plugin.UseLocal(db)) return true;
            var nativeDesign = db.DesignId != 0 ? db.DesignId : db.Id;
            var next = plugin.settings.Next(db.Id, plugin.settings.Resolve(db.Id, nativeDesign));
            if (!plugin.DesignExists(int.Parse(next))) throw new InvalidOperationException("游戏中找不到目标皮肤资源，请更新游戏或检查映射");
            plugin.settings.SelectedSkins[db.Id.ToString("D6")] = next;
            plugin.Save();
            plugin.refreshPending = true;
            plugin.Logger.LogInfo($"Local skin {db.Id:D6} -> {next}");
        } catch (Exception ex) { plugin.ShowError(ex); }
        return false; // Local selection never invokes the native skin-set request.
    }

    private static int ViewerId(CostumeDBInfo db) =>
        instance?.UseLocal(db) == true ? db.CostumeDesignId : db.Id;

    private static int ViewerDesign(CostumeDBInfo db) =>
        instance?.UseLocal(db) == true ? db.CostumeDesignId : db.DesignId;

    internal static IEnumerable<CodeInstruction> ViewerTranspiler(IEnumerable<CodeInstruction> instructions)
    {
        var id = AccessTools.Method(typeof(CostumeDBInfo), "get_Id");
        var design = AccessTools.Method(typeof(CostumeDBInfo), "get_DesignId");
        var viewerId = AccessTools.Method(typeof(Plugin), nameof(ViewerId));
        var viewerDesign = AccessTools.Method(typeof(Plugin), nameof(ViewerDesign));
        var count = 0;
        foreach (var code in instructions) {
            if (code.Calls(id) || code.Calls(design)) {
                code.operand = code.Calls(id) ? viewerId : viewerDesign;
                code.opcode = OpCodes.Call;
                count++;
            }
            yield return code;
        }
        if (count != 2) throw new InvalidOperationException("Skill viewer code changed; skin hook is incompatible");
    }

    private bool IsPrestigeSkin(int id) => prestigeTableLookup != null && prestigeTableLookup(id) != null;

    private bool IsCostumeEntry(int id) => costumeTableLookup != null && costumeTableLookup(id) != null;

    private (int ItemType, int ItemId) ResolveInventorySlot(CostumeDBInfo db)
    {
        var design = db.CostumeDesignId;
        try {
            return settings.ResolveInventorySlot(db.Id, db.DesignId, design, db.IsUsePrestigeSkin,
                Owns, IsPrestigeSkin, IsCostumeEntry);
        } catch (Exception ex) {
            if (!lookupWarning) Logger.LogWarning("Skin inventory slot fallback, using native UI: " + ex.GetType().Name);
            lookupWarning = true;
            return db.IsUsePrestigeSkin ? (45, db.DesignId != 0 ? db.DesignId : db.Id) : (11, db.Id);
        }
    }

    private static bool SlotUsesPrestigeSkin(CostumeDBInfo db) =>
        instance != null ? instance.ResolveInventorySlot(db).ItemType == 45 : db.IsUsePrestigeSkin;

    private static int SlotCostumeDesignId(CostumeDBInfo db) =>
        instance != null ? instance.ResolveInventorySlot(db).ItemId : db.CostumeDesignId;

    internal static IEnumerable<CodeInstruction> SlotTranspiler(IEnumerable<CodeInstruction> instructions)
    {
        var isPrestige = AccessTools.Method(typeof(CostumeDBInfo), "get_IsUsePrestigeSkin");
        var designId = AccessTools.Method(typeof(CostumeDBInfo), "get_CostumeDesignId");
        var slotUsesPrestige = AccessTools.Method(typeof(Plugin), nameof(SlotUsesPrestigeSkin));
        var slotDesignId = AccessTools.Method(typeof(Plugin), nameof(SlotCostumeDesignId));
        var count = 0;
        foreach (var code in instructions) {
            if (code.Calls(isPrestige)) {
                code.operand = slotUsesPrestige;
                code.opcode = OpCodes.Call;
                count++;
            } else if (code.Calls(designId)) {
                code.operand = slotDesignId;
                code.opcode = OpCodes.Call;
                count++;
            }
            yield return code;
        }
        if (count != 2) throw new InvalidOperationException("Inventory slot code changed; skin hook is incompatible");
    }

    private void Reload()
    {
        if (!File.Exists(settingsPath)) { settings = SkinSettings.Defaults(); Save(); return; }
        var json = File.ReadAllText(settingsPath);
        if (json == lastContents) return;
        var loaded = JsonConvert.DeserializeObject<SkinSettings>(json) ?? throw new InvalidDataException("皮肤配置为空");
        loaded.Validate();
        settings = loaded; lastContents = json; validDesigns.Clear(); refreshPending = true;
        Logger.LogInfo($"Loaded {settings.Mappings.Count} local skin mapping(s)");
    }

    private void Save()
    {
        settings.Validate();
        Directory.CreateDirectory(Path.GetDirectoryName(settingsPath)!);
        var json = JsonConvert.SerializeObject(settings, JsonOptions);
        var temp = settingsPath + ".plugin.tmp";
        File.WriteAllText(temp, json);
        if (File.Exists(settingsPath)) File.Replace(temp, settingsPath, null); else File.Move(temp, settingsPath);
        lastContents = json;
    }

    private void Update()
    {
        if (!hooksReady) return;
        if (Time.unscaledTime >= nextPoll) {
            nextPoll = Time.unscaledTime + 1;
            try { Reload(); } catch (Exception ex) { if (noticeUntil < Time.unscaledTime) ShowError(ex); }
        }
        if (!refreshPending) return;
        refreshPending = false;
        foreach (var ui in FindObjectsOfType<CharUI>()) {
            if (!ui.isActiveAndEnabled || CharacterData.GetValue(ui) == null) continue;
            try { ui.RefreshCostumeUI(); ui.SetCharIllust(null); }
            catch (Exception ex) { ShowError(ex); }
        }
    }

    private void ShowError(Exception ex)
    {
        notice = "Skin: " + ex.GetBaseException().Message;
        noticeUntil = Time.unscaledTime + 6;
        Logger.LogWarning(notice);
    }

    private void OnGUI()
    {
        if (Time.unscaledTime < noticeUntil) GUI.Box(new Rect(20, 20, Mathf.Min(680, Screen.width - 40), 65), notice);
    }
}
