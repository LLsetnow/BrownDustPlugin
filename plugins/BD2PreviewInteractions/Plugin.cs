using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace BD2PreviewInteractions;

[BepInPlugin(PluginId, "BD2 Preview Interactions", "0.5.9")]
[BepInDependency("lynesth.bd2.browndustx", BepInDependency.DependencyFlags.SoftDependency)]
public sealed class Plugin : BaseUnityPlugin
{
    private const string PluginId = "local.bd2.previewinteractions";

    internal static Plugin? Instance { get; private set; }
    internal static LocalInteractionSettings Settings { get; private set; } = new();

    private Harmony? nativePatches;
    private Harmony? nativeUnlockPatches;
    private Harmony? nativeRewardPatches;
    private Harmony? animFallbackPatches;
    private MethodInfo? rawDataInstance;
    private MethodInfo? nativeRewardOwner;
    private MethodInfo? nativeSelectedId;
    private MethodInfo? nativeInteractionId;
    private FieldInfo? controllerSpineField;
    private readonly HashSet<string> loggedAnimFallbacks = new(StringComparer.Ordinal);
    private SpineInteractionUI? nativeListOwner;
    private Dictionary<int, int>? localOnlyEntries;
    private List<int>? originalNativeIds;
    private List<int>? preparedNativeIds;
    private List<int>? nativeVisibleIds;
    private SpineInteractionUI? emptyNativeUi;
    private ConfigEntry<bool> applyEnabledMods = null!;
    private ConfigEntry<bool> useNativeDatingEntries = null!;
    private string notice = "";
    private float noticeUntil;

    internal bool ApplyEnabledMods => applyEnabledMods.Value;

    private void Awake()
    {
        Instance = this;
        applyEnabledMods = Config.Bind("Scenes", "ApplyEnabledDatingMods", true,
            "Apply the enabled BrownDustX mod to local previews.");
        useNativeDatingEntries = Config.Bind("Scenes", "UseNativeDatingEntries", true,
            "Schema v1 migration. Schema v2 has independent P and native entry settings.");
        ReloadSettings();

        nativePatches = Install("native", patches =>
        {
            rawDataInstance = RequireMethod(typeof(RawDataManager).BaseType!, "get_Instance");
            patches.Patch(SetUiMethod(), prefix: Hook(nameof(PrepareNativeEntries)));
        });
        if (nativePatches != null) nativeRewardPatches = Install("native-reward", InstallNativeRewardHook);
        // Leave episode availability to the game on the three-argument UI.
        if (nativeRewardPatches != null && SetUiMethod().GetParameters().Length == 2)
            nativeUnlockPatches = Install("native-unlock", InstallNativeUnlockHook);
        animFallbackPatches = Install("anim-fallback", InstallVersionedAnimFallbackHooks);
    }

    private Harmony? Install(string name, Action<Harmony> install)
    {
        var patches = new Harmony(PluginId + "." + name);
        try
        {
            install(patches);
            Logger.LogInfo($"Dating {name} hooks ready.");
            return patches;
        }
        catch (Exception error)
        {
            patches.UnpatchSelf();
            Logger.LogWarning($"Dating {name} hooks unavailable: {error}");
            return null;
        }
    }

    private static MethodInfo SetUiMethod() =>
        // 2.42.10 adds a flag. Keep its value under game control and only bind the first two arguments.
        AccessTools.Method(typeof(SpineInteractionUI), "SetUI", new[] { typeof(int), typeof(List<int>), typeof(bool) }) ??
        RequireMethod(typeof(SpineInteractionUI), "SetUI", typeof(int), typeof(List<int>));

    private static MethodInfo RequireMethod(Type type, string name, params Type[] parameters) =>
        AccessTools.Method(type, name, parameters) ?? throw new MissingMethodException(type.FullName, name);

    private static HarmonyMethod Hook(string name) => new HarmonyMethod(typeof(Plugin), name);

    private static void InstallNativeUnlockHook(Harmony patches)
    {
        var assembly = typeof(SpineInteractionUI).Assembly;
        var current = assembly.GetType("ὪὮὨὤὤὢὯὤὩὡὨ");
        var owner = current ?? assembly.GetType("ὣὥὯὤὡὤὨὠὢὨὢ", true)!;
        var output = typeof(int).MakeByRefType();
        var check = RequireMethod(owner, current != null ? "ὪὠὩὭὫὤὥὩὠὡὢ" : "ὢὧὭὠὬὨὧὫὦὨὦ", typeof(Proto.Design.common.LobbySettingItemTable), output, output);
        if (!check.IsStatic || check.ReturnType != typeof(bool) ||
            !check.GetParameters()[1].IsOut || !check.GetParameters()[2].IsOut)
            throw new MissingMethodException("Native dating episode check");
        patches.Patch(check, postfix: Hook(nameof(NativeUnlockPostfix)));
    }

    private static void NativeUnlockPostfix(Proto.Design.common.LobbySettingItemTable? __0,
        int __1, int __2, ref bool __result)
    {
        var plugin = Instance;
        if (__result || plugin == null || plugin.nativeListOwner == null ||
            plugin.localOnlyEntries == null || plugin.nativeVisibleIds == null ||
            !NativeDatingEntries.CanPreview(__0, __1, __2, plugin.nativeVisibleIds)) return;

        // Protect the local selection before the UI can start the interaction.
        plugin.localOnlyEntries[__0!.Id] = __0.InteractionId;
        __result = true;
        plugin.Logger.LogInfo($"Local dating preview: item {__0.Id}, group {__1}, episode {__2}.");
    }

    private void InstallNativeRewardHook(Harmony patches)
    {
        var controller = typeof(SpineInteractionActionController);
        var parameters = new[] { typeof(SpineInteractionPoint) };
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        // Game builds use different obfuscated names for the point reward helper.
        MethodInfo? claimReward = null;
        foreach (var name in new[] { "ὯὪὦὧὪὪὡὣὨὡὨ", "ὫὩὯὭὤὬὬὢὦὥὡ", "ὭὧὩὡὤὢὩὪὯὭὭ", "ὦὯὢὡὢὭὦὪὡὪὠ", "ὢὫὯὩὡὯὣὭὠὢὧ", "ὥὧὭὤὭὯὤὡὭὩὡ", "ὬὣὥὯὠὩὧὦὦὠὡ" })
        {
            claimReward = controller.GetMethod(name, flags, null, parameters, null);
            if (claimReward != null) break;
        }
        if (claimReward?.ReturnType != typeof(void)) throw new MissingMethodException("Spine interaction point reward helper");
        nativeRewardOwner = RequireMethod(controller, "get_RootUI");
        nativeInteractionId = RequireMethod(controller, "get_CurInteractionGroupId");
        nativeSelectedId = RequireMethod(typeof(SpineInteractionUI), "get_CurrentSelectItemId");
        patches.Patch(claimReward, prefix: Hook(nameof(NativeRewardPrefix)));
    }

    private void InstallVersionedAnimFallbackHooks(Harmony patches)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var controller = typeof(SpineInteractionActionController);

        FieldInfo? spineField = null;
        foreach (var field in controller.GetFields(flags))
        {
            if (field.FieldType == typeof(SpineAnimationObject))
            {
                if (spineField != null) throw new AmbiguousMatchException("Multiple SpineAnimationObject fields on SpineInteractionActionController");
                spineField = field;
            }
        }
        controllerSpineField = spineField ?? throw new MissingFieldException(controller.FullName, nameof(SpineAnimationObject));

        MethodInfo? resolveGroupAnim = null;
        foreach (var method in controller.GetMethods(flags))
        {
            if (method.ReturnType != typeof(string)) continue;
            var ps = method.GetParameters();
            if (ps.Length == 2 && ps[0].ParameterType == typeof(SpineInteractionGroupData) && ps[1].ParameterType == typeof(string))
            {
                if (resolveGroupAnim != null) throw new AmbiguousMatchException("Multiple group animation resolver methods on SpineInteractionActionController");
                resolveGroupAnim = method;
            }
        }
        if (resolveGroupAnim == null) throw new MissingMethodException(controller.FullName, "ResolveVersionedAnimation");
        patches.Patch(resolveGroupAnim, postfix: Hook(nameof(ControllerVersionedAnimPostfix)));

        var pointAnimMethod = RequireMethod(
            typeof(SpineInteractionPoint),
            "GetAnimationMotionName",
            typeof(string),
            typeof(int),
            typeof(SpineAnimationObject));
        patches.Patch(pointAnimMethod, finalizer: Hook(nameof(PointVersionedAnimFinalizer)));
    }

    private void ReloadSettings()
    {
        try { Settings = LocalInteractionSettings.Read(useNativeDatingEntries.Value); }
        catch (Exception error) { Logger.LogWarning($"Dating settings could not be read: {error.Message}"); }
    }

    private static bool PrepareNativeEntries(SpineInteractionUI __instance, ref int __0, ref List<int> __1)
    {
        var plugin = Instance;
        if (plugin == null) return true;

        plugin.emptyNativeUi = null;
        plugin.ReloadSettings();

        // SetUI can receive the list retained by the last open. Use the caller's
        // original list so our additions never count as owned entries.
        var incoming = __1 != null && ReferenceEquals(__1, plugin.preparedNativeIds) ? plugin.originalNativeIds : __1;
        var visible = plugin.BuildNativeList(incoming, out var added);
        plugin.preparedNativeIds = ReferenceEquals(visible, incoming) ? null : visible;
        plugin.originalNativeIds = plugin.preparedNativeIds == null ? null : incoming;
        plugin.localOnlyEntries = added ?? new Dictionary<int, int>();
        plugin.nativeListOwner = Settings.Enabled && Settings.NativeEntriesEnabled ? __instance : null;
        plugin.nativeVisibleIds = visible ?? incoming ?? new List<int>();
        if (ReferenceEquals(visible, __1)) return true;

        __1 = visible ?? new List<int>();
        plugin.Logger.LogInfo($"Native dating list: {__1.Count} visible, {added?.Count ?? 0} added from settings.");
        if (__1.Count == 0)
        {
            // SetUI selects and loads its first argument even when its list is empty.
            plugin.emptyNativeUi = __instance;
            plugin.StartCoroutine(plugin.CloseEmptyNativeUi(__instance));
            return false;
        }

        if (!__1.Contains(__0)) __0 = __1[0];
        return true;
    }

    private List<int>? BuildNativeList(List<int>? incoming, out Dictionary<int, int>? added)
    {
        added = null;
        var inject = Settings.NativeEntriesEnabled && Settings.EnabledNativeScenes.Count > 0 && nativeRewardPatches != null;
        if (!Settings.Enabled || (!inject && Settings.NativeEntriesEnabled && Settings.HiddenNativeScenes.Count == 0)) return incoming;

        try
        {
            var manager = rawDataInstance?.Invoke(null, null) as RawDataManager;
            var rows = manager?.GetLobbySettingItemTableList();
            if (manager == null || rows == null || rows.Count == 0)
            {
                Logger.LogWarning("Native dating list unchanged because the lobby table is unavailable.");
                return incoming;
            }

            var visible = NativeDatingEntries.Filter((IEnumerable<int>?)incoming ?? Array.Empty<int>(), rows,
                Settings.NativeEntriesEnabled, Settings.HiddenNativeScenes);
            if (inject)
                added = NativeDatingEntries.AppendConfigured(visible, Settings.EnabledNativeScenes, rows,
                    manager.GetSpineInteractionTable, message => Logger.LogWarning(message));
            return visible;
        }
        catch (Exception error)
        {
            Logger.LogWarning($"Native dating list unchanged: {error.GetBaseException().Message}");
            return incoming;
        }
    }

    private static bool NativeRewardPrefix(SpineInteractionActionController __instance)
    {
        var plugin = Instance;
        if (plugin?.localOnlyEntries is not { Count: > 0 } added) return true;

        try
        {
            return plugin.nativeRewardOwner?.Invoke(__instance, null) is not SpineInteractionUI ui ||
                ui != plugin.nativeListOwner || plugin.nativeSelectedId?.Invoke(ui, null) is not int rowId ||
                !added.TryGetValue(rowId, out var interactionId) ||
                plugin.nativeInteractionId?.Invoke(__instance, null) is not int currentInteractionId ||
                currentInteractionId != interactionId;
        }
        catch (Exception error)
        {
            plugin.Logger.LogWarning($"Cannot identify local-only native reward: {error.GetBaseException().Message}");
            return true;
        }
    }

    private static void ControllerVersionedAnimPostfix(SpineInteractionActionController __instance, string __1, ref string __result)
    {
        var plugin = Instance;
        if (plugin?.controllerSpineField == null || string.IsNullOrEmpty(__result) || string.Equals(__result, __1, StringComparison.Ordinal))
            return;

        try
        {
            if (plugin.controllerSpineField.GetValue(__instance) is not SpineAnimationObject spine || spine == null)
                return;
            if (VersionedAnimationFallback.TryResolveMissing(__1, __result, spine.HasAnimation, out var fallback))
            {
                var requested = __result;
                __result = fallback;
                plugin.LogAnimFallbackOnce(requested, fallback);
            }
        }
        catch (Exception error)
        {
            plugin.Logger.LogWarning($"Versioned dating animation fallback failed: {error.GetBaseException().Message}");
        }
    }

    private static Exception? PointVersionedAnimFinalizer(Exception? __exception, string __0, SpineAnimationObject? __2, ref string __result)
    {
        if (__exception == null || __2 == null || string.IsNullOrEmpty(__0))
            return __exception;

        var plugin = Instance;
        try
        {
            if (VersionedAnimationFallback.TryResolvePointException(__0, __exception.Message, __2.HasAnimation, out var fallback))
            {
                __result = fallback;
                plugin?.LogAnimFallbackOnce(__0 + " (point)", fallback);
                return null;
            }
        }
        catch (Exception error)
        {
            plugin?.Logger.LogWarning($"Point versioned animation fallback failed: {error.GetBaseException().Message}");
        }

        return __exception;
    }

    private void LogAnimFallbackOnce(string requested, string fallback)
    {
        var key = requested + "->" + fallback;
        if (loggedAnimFallbacks.Add(key))
            Logger.LogInfo($"Fallback missing versioned dating animation '{requested}' -> '{fallback}'.");
    }

    private IEnumerator CloseEmptyNativeUi(SpineInteractionUI ui)
    {
        yield return null;
        if (ui == null || emptyNativeUi != ui) yield break;
        emptyNativeUi = null;
        ui.CloseUI();
        Notify("没有启用的约会入口");
    }

    private void OnDestroy()
    {
        animFallbackPatches?.UnpatchSelf();
        nativeUnlockPatches?.UnpatchSelf();
        nativeRewardPatches?.UnpatchSelf();
        nativePatches?.UnpatchSelf();
        Instance = null;
    }

    private void OnGUI()
    {
        if (Time.unscaledTime >= noticeUntil || string.IsNullOrEmpty(notice)) return;
        var rect = new Rect(Math.Max(12, (Screen.width - 520) / 2), Screen.height - 88, Math.Min(520, Screen.width - 24), 48);
        GUI.Box(rect, notice);
    }

    internal void Notify(string message)
    {
        Logger.LogInfo(message);
        notice = message;
        noticeUntil = Time.unscaledTime + 6f;
    }

    internal void LogDiagnostic(string message) => Logger.LogWarning(message);
}
