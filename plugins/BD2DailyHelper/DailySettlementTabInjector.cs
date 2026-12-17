using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using BepInEx.Logging;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace BD2DailyHelper;

internal sealed partial class DailySettlementTabInjector
{
    private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private const string TabObjectName = "TabButton_BD2DailyHelper";
    private const string PageObjectName = "BD2DailyHelper_Page";

    private sealed class TabState
    {
        public DailySettlementUI Ui = null!;
        public GameObject TabButtonObj = null!;
        public ButtonOnOffComponent TabButton = null!;
        public GameObject PageRoot = null!;
        public ButtonOnOffComponent BulkRunButton = null!;
        public TMP_Text StatusText = null!;

        public TMP_Text PassTitle = null!;
        public TMP_Text PassSubtitle = null!;
        public Button TogglePassEnabledBtn = null!;
        public Button TogglePassMissionsBtn = null!;
        public Button TogglePassRewardsBtn = null!;

        public TMP_Text AchTitle = null!;
        public TMP_Text AchSubtitle = null!;
        public Button ToggleAchEnabledBtn = null!;
        public Button ToggleAchClearBtn = null!;
        public Button ToggleAchLevelsBtn = null!;

        public TMP_Text ArenaTitle = null!;
        public TMP_Text ArenaSubtitle = null!;
        public Button ToggleMirrorBtn = null!;
        public Button ToggleColosseumBtn = null!;
        public Button ToggleFreeOnlyBtn = null!;
        public TMP_Text GoldSubtitle = null!;
        public TMP_Text EventEnergySubtitle = null!;
        public TMP_Text Multiplier = null!;
        public TMP_Text MirrorCount = null!;
        public TMP_Text GoldCount = null!;

        public bool IsPluginTabActive;
        public bool CardStyleSampled;
        public readonly TalkChoice?[] SelectedTalks = new TalkChoice?[3];
        public readonly Button[] TalkSlots = new Button[3];
        public Button TalkStart = null!;
        public TMP_Text TalkHint = null!;
        public GameObject? Picker;
        public readonly List<Image> CardBackgroundImages = new();
    }

    private readonly GameBridge bridge;
    private readonly DailyTaskRunner runner;
    private readonly Func<System.Collections.IEnumerator, Coroutine> startHostCoroutine;
    private readonly Func<DailyHelperSettings> getSettings;
    private readonly Action<DailyHelperSettings> saveSettings;
    private readonly Action<string> notify;
    private readonly ManualLogSource logger;
    private readonly Dictionary<int, TabState> states = new();
    private bool loggedTabDiagnostics;

    private FieldInfo? fTabDaily;
    private FieldInfo? fTabShortcut;
    private FieldInfo? fGoDailyParent;
    private FieldInfo? fGoShortcutParent;
    private FieldInfo? fTextTitle;
    private FieldInfo? fSpriteTitle;
    private FieldInfo? fLoopSettlement;
    private FieldInfo? fButtonBulk;
    private FieldInfo? fTextRemainTime;
    private FieldInfo? fBocUiSpriteOn;
    private FieldInfo? fBocUiSpriteOff;
    private FieldInfo? fBocObjOn;
    private FieldInfo? fBocObjOff;
    private FieldInfo? fUiSpriteAtlas;

    internal DailySettlementTabInjector(
        GameBridge bridge,
        DailyTaskRunner runner,
        Func<System.Collections.IEnumerator, Coroutine> startHostCoroutine,
        Func<DailyHelperSettings> getSettings,
        Action<DailyHelperSettings> saveSettings,
        Action<string> notify,
        ManualLogSource logger)
    {
        this.bridge = bridge;
        this.runner = runner;
        this.startHostCoroutine = startHostCoroutine;
        this.getSettings = getSettings;
        this.saveSettings = saveSettings;
        this.notify = notify;
        this.logger = logger;
        ResolveUiFields();
    }

    private void ResolveUiFields()
    {
        var ds = typeof(DailySettlementUI);
        fTabDaily = ds.GetField("_tabButtonDailySettlement", AnyInstance);
        fTabShortcut = ds.GetField("_tabButtonContentShortcut", AnyInstance);
        fGoDailyParent = ds.GetField("_goDailySettlementParent", AnyInstance);
        fGoShortcutParent = ds.GetField("_goContentShortcutParent", AnyInstance);
        fTextTitle = ds.GetField("_textTitle", AnyInstance);
        fSpriteTitle = ds.GetField("_spriteTitle", AnyInstance);
        fLoopSettlement = ds.GetField("_loopScrollRectSettlement", AnyInstance);
        fButtonBulk = ds.GetField("_buttonBulkSettlement", AnyInstance);
        fTextRemainTime = ds.GetField("_textRemainTime", AnyInstance);

        var boc = typeof(ButtonOnOffComponent);
        fBocUiSpriteOn = boc.GetField("_uiSpriteOn", AnyInstance);
        fBocUiSpriteOff = boc.GetField("_uiSpriteOff", AnyInstance);
        fBocObjOn = boc.GetField("_objOn", AnyInstance);
        fBocObjOff = boc.GetField("_objOff", AnyInstance);

        fUiSpriteAtlas = typeof(UISprite).GetField("_spriteAtlas", AnyInstance);
    }

    internal void OnUiCreatedOrActivated(DailySettlementUI ui)
    {
        if (!bridge.IsReady || ui == null) return;
        try
        {
            var state = EnsureState(ui);
            if (state == null) return;

            TrySampleNativeCardBackground(ui, state);

            // Reset to native tab whenever DailySettlementUI opens fresh so native layout stays predictable.
            if (state.IsPluginTabActive)
            {
                state.IsPluginTabActive = false;
                state.PageRoot.SetActive(false);
                state.TabButton.Set(false);
            }
            RefreshUiValues(state);
        }
        catch (Exception ex)
        {
            logger.LogWarning("DailySettlement tab setup failed: " + ex);
        }
    }

    internal void OnNativeSetDailySettlement(DailySettlementUI ui)
    {
        if (ui == null) return;
        if (!states.TryGetValue(ui.GetInstanceID(), out var state)) return;
        TrySampleNativeCardBackground(ui, state);
        if (state.IsPluginTabActive)
        {
            var goDaily = fGoDailyParent?.GetValue(ui) as GameObject;
            if (goDaily != null) goDaily.SetActive(false);
            state.PageRoot.SetActive(true);
            RefreshUiValues(state);
        }
    }

    internal void OnNativeSwitchTab(DailySettlementUI ui, object newTabValue)
    {
        if (ui == null) return;
        if (!states.TryGetValue(ui.GetInstanceID(), out var state)) return;
        int tabInt = Convert.ToInt32(newTabValue);
        if (tabInt == -1) return;

        if (state.IsPluginTabActive)
        {
            state.IsPluginTabActive = false;
            state.PageRoot.SetActive(false);
            state.TabButton.Set(false);
        }
    }

    internal bool HandleClick(DailySettlementUI ui, GameObject? clicked)
    {
        if (ui == null || clicked == null) return false;
        if (!states.TryGetValue(ui.GetInstanceID(), out var state)) return false;

        // Our buttons are wired directly via UnityEngine.UI.Button.onClick (with stale persistent listeners cleared).
        // Returning true consumes any stray native OnClickUI dispatch without double-triggering.
        if (IsInside(clicked, state.TabButtonObj) || IsInside(clicked, state.PageRoot))
            return true;

        return false;
    }

    private TabState? EnsureState(DailySettlementUI ui)
    {
        int id = ui.GetInstanceID();
        if (states.TryGetValue(id, out var existing) &&
            existing.PageRoot != null &&
            existing.TabButtonObj != null)
        {
            return existing;
        }

        var tabDaily = fTabDaily?.GetValue(ui) as ButtonOnOffComponent;
        var tabShortcut = fTabShortcut?.GetValue(ui) as ButtonOnOffComponent;
        var goDailyParent = fGoDailyParent?.GetValue(ui) as GameObject;
        var bulkBtnTemplate = fButtonBulk?.GetValue(ui) as ButtonOnOffComponent;
        var titleText = fTextTitle?.GetValue(ui) as TMP_Text;

        if (tabDaily == null || tabShortcut == null || goDailyParent == null || bulkBtnTemplate == null || titleText == null)
        {
            logger.LogWarning("Missing expected DailySettlementUI serialized fields.");
            return null;
        }

        DestroyOrphanClones(tabShortcut.transform.parent, TabObjectName);
        DestroyOrphanClones(goDailyParent.transform.parent, PageObjectName);

        GameObject? tab3Obj = null;
        GameObject? pageRoot = null;

        try
        {
            // 1. Clone left sidebar tab button directly below _tabButtonContentShortcut
            tab3Obj = UnityEngine.Object.Instantiate(tabShortcut.gameObject, tabShortcut.transform.parent);
            tab3Obj.name = TabObjectName;

            var tab3Rect = tab3Obj.GetComponent<RectTransform>();
            var tab1Rect = tabDaily.GetComponent<RectTransform>();
            var tab2Rect = tabShortcut.GetComponent<RectTransform>();
            if (tab3Rect != null && tab1Rect != null && tab2Rect != null &&
                tabShortcut.transform.parent.GetComponent<LayoutGroup>() == null)
            {
                var delta = tab2Rect.anchoredPosition - tab1Rect.anchoredPosition;
                tab3Rect.anchoredPosition = tab2Rect.anchoredPosition + delta;
            }

            var tab3Btn = tab3Obj.GetComponent<ButtonOnOffComponent>();
            if (tab3Btn == null)
            {
                UnityEngine.Object.Destroy(tab3Obj);
                return null;
            }

            ConfigureSidebarTabVisual(tab3Btn, titleText);
            tab3Btn.Set(false);

            // 2. Clone _goDailySettlementParent for our page shell
            pageRoot = UnityEngine.Object.Instantiate(goDailyParent, goDailyParent.transform.parent);
            pageRoot.name = PageObjectName;
            pageRoot.SetActive(false);

            // Clean cloned bulk currency icons next to the bottom action button
            foreach (var sci in pageRoot.GetComponentsInChildren<SimpleCurrencyItem>(true))
            {
                if (sci != null && sci.transform.parent != null)
                    sci.transform.parent.gameObject.SetActive(false);
            }

            // Locate cloned bulk button & footer status label inside pageRoot
            ButtonOnOffComponent? pageBulkBtn = null;
            foreach (var b in pageRoot.GetComponentsInChildren<ButtonOnOffComponent>(true))
            {
                pageBulkBtn = b;
                break;
            }
            if (pageBulkBtn == null)
            {
                pageBulkBtn = UnityEngine.Object.Instantiate(bulkBtnTemplate, pageRoot.transform);
            }
            pageBulkBtn.gameObject.name = "Button_RunAllDailyHelper";
            ConfigureButtonLabel(pageBulkBtn, "一键完成以上任务", minFontSize: 16f, maxFontSize: 28f);
            pageBulkBtn.Set(true);

            TMP_Text? statusText = null;
            var origRemain = fTextRemainTime?.GetValue(ui) as TMP_Text;
            foreach (var t in pageRoot.GetComponentsInChildren<TMP_Text>(true))
            {
                if (origRemain != null && t.gameObject.name == origRemain.gameObject.name)
                {
                    statusText = t;
                    break;
                }
            }
            if (statusText == null)
            {
                statusText = CreateLabel(pageRoot.transform, titleText, 22f, TextAlignmentOptions.Left, Color.white);
                var rt = statusText.rectTransform;
                rt.anchorMin = new Vector2(0f, 0f);
                rt.anchorMax = new Vector2(0.65f, 0f);
                rt.pivot = new Vector2(0f, 0f);
                rt.anchoredPosition = new Vector2(24f, 24f);
                rt.sizeDelta = new Vector2(0f, 44f);
            }
            else
            {
                var rt = statusText.rectTransform;
                if (rt.sizeDelta.x > 0f && rt.sizeDelta.x < 720f)
                    rt.sizeDelta = new Vector2(720f, Math.Max(rt.sizeDelta.y, 40f));
                statusText.overflowMode = TextOverflowModes.Ellipsis;
            }

            // Replace cloned LoopScrollRect area with a brand-new clean VerticalLayoutGroup container
            RectTransform contentHost = PrepareContentContainer(pageRoot);

            var state = new TabState
            {
                Ui = ui,
                TabButtonObj = tab3Obj,
                TabButton = tab3Btn,
                PageRoot = pageRoot,
                BulkRunButton = pageBulkBtn,
                StatusText = statusText
            };

            BuildConfigRows(state, contentHost, titleText);
            BuildTalkRow(state, contentHost, titleText);
            CreateTaskConfigRow(state, contentHost, titleText, "活动战斗", out _, out state.EventEnergySubtitle, out _);

            int wiredTabButtons = WireButton(tab3Obj, () => ActivatePluginTab(state));
            WireButton(pageBulkBtn.gameObject, () => StartRunAll(state));
            WireRowToggles(state);

            if (!loggedTabDiagnostics)
            {
                loggedTabDiagnostics = true;
                logger.LogInfo($"BD2DailyHelper tab attached (wiredButtons={wiredTabButtons}, hierarchy={DescribeTabHierarchy(tab3Obj)})");
            }

            states[id] = state;
            return state;
        }
        catch
        {
            if (tab3Obj != null) UnityEngine.Object.Destroy(tab3Obj);
            if (pageRoot != null) UnityEngine.Object.Destroy(pageRoot);
            throw;
        }
    }

    private static void DestroyOrphanClones(Transform? parent, string objectName)
    {
        if (parent == null) return;
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            var child = parent.GetChild(i);
            if (child != null && child.name == objectName)
            {
                child.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(child.gameObject);
            }
        }
    }

    private static RectTransform PrepareContentContainer(GameObject pageRoot)
    {
        RectTransform? newContainer = null;
        foreach (var lsr in pageRoot.GetComponentsInChildren<LoopScrollRect>(true))
        {
            var scrollGo = lsr.gameObject;
            var scrollRt = scrollGo.GetComponent<RectTransform>();
            var parentRt = scrollGo.transform.parent;
            if (parentRt != null && scrollRt != null)
            {
                var containerGo = new GameObject("BD2DailyHelper_List", typeof(RectTransform));
                containerGo.transform.SetParent(parentRt, false);
                containerGo.transform.SetSiblingIndex(scrollGo.transform.GetSiblingIndex());

                var rt = containerGo.GetComponent<RectTransform>();
                rt.anchorMin = scrollRt.anchorMin;
                rt.anchorMax = scrollRt.anchorMax;
                rt.pivot = scrollRt.pivot;
                rt.anchoredPosition = scrollRt.anchoredPosition;
                rt.sizeDelta = scrollRt.sizeDelta;
                rt.offsetMin = scrollRt.offsetMin;
                rt.offsetMax = scrollRt.offsetMax;
                newContainer = rt;
            }

            scrollGo.SetActive(false);
            UnityEngine.Object.Destroy(scrollGo);
            break;
        }

        if (newContainer == null)
        {
            var containerGo = new GameObject("BD2DailyHelper_List", typeof(RectTransform));
            containerGo.transform.SetParent(pageRoot.transform, false);
            var rt = containerGo.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.02f, 0.14f);
            rt.anchorMax = new Vector2(0.98f, 0.96f);
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            newContainer = rt;
        }

        newContainer.gameObject.AddComponent<RectMask2D>();
        var background = newContainer.gameObject.AddComponent<Image>();
        background.color = Color.clear;
        var body = new GameObject("Rows", typeof(RectTransform)).GetComponent<RectTransform>();
        body.SetParent(newContainer, false);
        body.anchorMin = new Vector2(0f, 1f);
        body.anchorMax = new Vector2(1f, 1f);
        body.pivot = new Vector2(0.5f, 1f);
        body.anchoredPosition = body.sizeDelta = Vector2.zero;
        var scroll = newContainer.gameObject.AddComponent<ScrollRect>();
        scroll.viewport = newContainer;
        scroll.content = body;
        scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        scroll.scrollSensitivity = 48f;
        var fitter = body.gameObject.AddComponent<ContentSizeFitter>();
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        var vlg = body.gameObject.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 9f;
        vlg.padding = new RectOffset(8, 8, 10, 10);
        vlg.childAlignment = TextAnchor.UpperCenter;
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        return body;
    }

    private void BuildConfigRows(
        TabState state,
        RectTransform parent,
        TMP_Text refText)
    {
        // Row 1: All Passes
        var passRow = CreateTaskConfigRow(
            state,
            parent,
            refText,
            "全通行证奖励与任务",
            out state.PassTitle,
            out state.PassSubtitle,
            out var passToggleBar);
        state.TogglePassEnabledBtn = CreateConfigPill(passToggleBar, refText, "启用: 开", 170f);
        state.TogglePassMissionsBtn = CreateConfigPill(passToggleBar, refText, "领任务经验: 开", 200f);
        state.TogglePassRewardsBtn = CreateConfigPill(passToggleBar, refText, "领等级奖励: 开", 200f);

        // Row 2: Achievements + Level Rewards
        var achRow = CreateTaskConfigRow(
            state,
            parent,
            refText,
            "成就与成就等级奖励",
            out state.AchTitle,
            out state.AchSubtitle,
            out var achToggleBar);
        state.ToggleAchEnabledBtn = CreateConfigPill(achToggleBar, refText, "启用: 开", 170f);
        state.ToggleAchClearBtn = CreateConfigPill(achToggleBar, refText, "常规/称号成就: 开", 220f);
        state.ToggleAchLevelsBtn = CreateConfigPill(achToggleBar, refText, "成就等级奖励: 开", 210f);

        state.TogglePassEnabledBtn.transform.SetAsLastSibling();
        state.ToggleAchEnabledBtn.transform.SetAsLastSibling();
        CreateTaskConfigRow(state, parent, refText, "镜中之战",
            out state.ArenaTitle, out state.ArenaSubtitle, out var mirror);
        state.Multiplier = CreateStepper(mirror, refText, state, s => s.MirrorMultiplier,
            (s, n) => s.MirrorMultiplier = n, 40);
        state.MirrorCount = CreateStepper(mirror, refText, state, s => s.MirrorBattles,
            (s, n) => s.MirrorBattles = n, int.MaxValue);
        state.ToggleMirrorBtn = CreateConfigPill(mirror, refText, "", 96f);

        CreateTaskConfigRow(state, parent, refText, "黄金竞技场（斗兽场）",
            out _, out state.GoldSubtitle, out var gold);
        state.ToggleFreeOnlyBtn = CreateConfigPill(gold, refText, "", 264f);
        state.GoldCount = CreateStepper(gold, refText, state, s => s.ColosseumBattles,
            (s, n) => s.ColosseumBattles = n, int.MaxValue);
        state.ToggleColosseumBtn = CreateConfigPill(gold, refText, "", 96f);
    }

    private TMP_Text CreateStepper(Transform parent, TMP_Text font, TabState state,
        Func<DailyHelperSettings, int> get, Action<DailyHelperSettings, int> set, int max)
    {
        var group = new GameObject("Stepper", typeof(RectTransform), typeof(LayoutElement), typeof(HorizontalLayoutGroup));
        group.transform.SetParent(parent, false);
        var groupLayout = group.GetComponent<LayoutElement>();
        groupLayout.preferredWidth = 302f;
        var hlg = group.GetComponent<HorizontalLayoutGroup>();
        hlg.spacing = 4f;
        hlg.childAlignment = TextAnchor.MiddleCenter;
        hlg.childControlWidth = true;
        hlg.childControlHeight = false;
        hlg.childForceExpandWidth = false;
        hlg.childForceExpandHeight = false;
        parent = group.transform;

        void AddStep(string label, int delta)
        {
            var button = CreateConfigPill(parent, font, label, 44f);
            button.targetGraphic.color = new Color(0.22f, 0.24f, 0.27f);
            WireToggle(button, state, s => set(s, (int)Math.Max(1L, Math.Min(max, (long)get(s) + delta))));
        }

        AddStep("-10", -10);
        AddStep("-", -1);
        var value = CreateLabel(parent, font, 19f, TextAlignmentOptions.Center,
            max == 40 ? new Color(0.15f, 0.7f, 1f) : Color.white);
        value.rectTransform.sizeDelta = new Vector2(134f, 42f);
        var layout = value.gameObject.AddComponent<LayoutElement>();
        layout.preferredWidth = 110f;
        layout.minWidth = 64f;
        value.enableWordWrapping = false;
        value.enableAutoSizing = true;
        value.fontSizeMin = 12f;
        value.fontSizeMax = 19f;
        AddStep("+", 1);
        AddStep("+10", 10);
        return value;
    }

    private void WireRowToggles(TabState state)
    {
        WireToggle(state.TogglePassEnabledBtn, state, s => s.PassEnabled = !s.PassEnabled);
        WireToggle(state.TogglePassMissionsBtn, state, s => s.ClaimPassMissions = !s.ClaimPassMissions);
        WireToggle(state.TogglePassRewardsBtn, state, s => s.ClaimPassRewards = !s.ClaimPassRewards);

        WireToggle(state.ToggleAchEnabledBtn, state, s => s.AchievementsEnabled = !s.AchievementsEnabled);
        WireToggle(state.ToggleAchClearBtn, state, s => s.ClaimAchievements = !s.ClaimAchievements);
        WireToggle(state.ToggleAchLevelsBtn, state, s => s.ClaimAchievementLevelRewards = !s.ClaimAchievementLevelRewards);

        WireToggle(state.ToggleMirrorBtn, state, s => s.MirrorWarEnabled = !s.MirrorWarEnabled);
        WireToggle(state.ToggleColosseumBtn, state, s => s.ColosseumEnabled = !s.ColosseumEnabled);
        WireToggle(state.ToggleFreeOnlyBtn, state, s => s.ArenaFreeTicketsOnly = !s.ArenaFreeTicketsOnly);
    }

    private void WireToggle(Button btn, TabState state, Action<DailyHelperSettings> mutator)
    {
        WireButton(btn.gameObject, () =>
        {
            if (runner.IsBusy) return;
            var s = getSettings();
            mutator(s);
            saveSettings(s);
            RefreshUiValues(state);
        });
    }

    private static GameObject CreateTaskConfigRow(
        TabState state,
        RectTransform parent,
        TMP_Text refText,
        string heading,
        out TMP_Text title,
        out TMP_Text subtitle,
        out Transform toggleBarTransform)
    {
        const float rowHeight = 100f;
        var card = new GameObject("DailyHelperCard", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        card.transform.SetParent(parent, false);

        var le = card.GetComponent<LayoutElement>();
        le.preferredHeight = rowHeight;
        le.minHeight = rowHeight;
        le.flexibleWidth = 1f;

        var img = card.GetComponent<Image>();
        img.color = new Color(0.145f, 0.16f, 0.185f, 0.96f);
        img.raycastTarget = true;
        state.CardBackgroundImages.Add(img);

        title = CreateLabel(card.transform, refText, 24f, TextAlignmentOptions.Left, Color.white);
        title.text = heading;
        title.enableWordWrapping = false;
        subtitle = CreateLabel(card.transform, refText, 19f, TextAlignmentOptions.Left, new Color(0.76f, 0.80f, 0.88f, 1f));
        var toggleBar = new GameObject("RowConfigBar", typeof(RectTransform));
        toggleBar.transform.SetParent(card.transform, false);
        card.AddComponent<ResponsiveTaskCard>().Setup(title.rectTransform, subtitle.rectTransform,
            toggleBar.GetComponent<RectTransform>(), le);
        toggleBarTransform = toggleBar.transform;
        return card;
    }

    private static TMP_Text CreateLabel(
        Transform parent,
        TMP_Text refText,
        float fontSize,
        TextAlignmentOptions alignment,
        Color color)
    {
        var go = new GameObject("Label", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var tmp = go.AddComponent<TextMeshProUGUI>();
        if (refText.font != null) tmp.font = refText.font;
        if (refText.fontSharedMaterial != null) tmp.fontSharedMaterial = refText.fontSharedMaterial;
        tmp.fontSize = fontSize;
        tmp.alignment = alignment;
        tmp.color = color;
        tmp.enableWordWrapping = true;
        tmp.overflowMode = TextOverflowModes.Ellipsis;
        tmp.raycastTarget = false;
        return tmp;
    }

    private static Button CreateConfigPill(Transform parent, TMP_Text refText, string label, float width)
    {
        // Native bulk buttons restore their own localized title when activated.
        var go = new GameObject("ConfigToggle", typeof(RectTransform), typeof(Image), typeof(Button), typeof(LayoutElement));
        go.transform.SetParent(parent, false);
        go.GetComponent<RectTransform>().sizeDelta = new Vector2(width, 42f);
        var layout = go.GetComponent<LayoutElement>();
        layout.minWidth = 0f;
        layout.preferredWidth = width;
        var button = go.GetComponent<Button>();
        button.targetGraphic = go.GetComponent<Image>();

        var caption = CreateLabel(go.transform, refText, 18f, TextAlignmentOptions.Center, Color.white);
        var rect = caption.rectTransform;
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(6f, 0f);
        rect.offsetMax = new Vector2(-6f, 0f);
        caption.enableWordWrapping = false;
        caption.enableAutoSizing = true;
        caption.fontSizeMin = 13f;
        caption.fontSizeMax = 18f;
        caption.text = label;
        return button;
    }

    private static void ConfigureButtonLabel(
        ButtonOnOffComponent comp,
        string text,
        float minFontSize,
        float maxFontSize)
    {
        comp.SetTextTitle(text);
        foreach (var tmp in comp.GetComponentsInChildren<TMP_Text>(true))
        {
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = minFontSize;
            tmp.fontSizeMax = maxFontSize;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            tmp.raycastTarget = false;
        }
    }

    private static int WireButton(GameObject root, Action onClicked)
    {
        foreach (var et in root.GetComponentsInChildren<EventTrigger>(true))
        {
            et.triggers?.Clear();
        }

        var buttons = root.GetComponentsInChildren<Button>(true);
        int wired = 0;

        if (buttons.Length > 0)
        {
            foreach (var btn in buttons)
            {
                if (btn == null) continue;
                btn.onClick = new Button.ButtonClickedEvent();
                btn.onClick.AddListener(() => onClicked());
                btn.interactable = true;
                EnsureRaycastTargetForButton(btn);
                wired++;
            }
            return wired;
        }

        var bg = root.GetComponent<Image>();
        if (bg == null)
        {
            bg = root.AddComponent<Image>();
            bg.color = new Color(0f, 0f, 0f, 0f);
        }
        bg.raycastTarget = true;

        var added = root.AddComponent<Button>();
        added.transition = Selectable.Transition.None;
        added.targetGraphic = bg;
        added.onClick.AddListener(() => onClicked());
        return 1;
    }

    private static void EnsureRaycastTargetForButton(Button btn)
    {
        if (btn.targetGraphic != null && btn.targetGraphic.enabled && btn.targetGraphic.raycastTarget)
            return;

        foreach (var g in btn.GetComponentsInChildren<Graphic>(true))
        {
            if (g != null && g.enabled && g.raycastTarget)
            {
                btn.targetGraphic = g;
                return;
            }
        }

        var img = btn.GetComponent<Image>();
        if (img == null)
        {
            var hitGo = new GameObject("HelperHitArea", typeof(RectTransform), typeof(Image));
            hitGo.transform.SetParent(btn.transform, false);
            var rt = hitGo.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            img = hitGo.GetComponent<Image>();
        }

        img.color = new Color(0f, 0f, 0f, 0f);
        img.enabled = true;
        img.raycastTarget = true;
        btn.transition = Selectable.Transition.None;
        btn.targetGraphic = img;
    }

    private void ConfigureSidebarTabVisual(ButtonOnOffComponent tabBtn, TMP_Text refText)
    {
        HideBadgeChildren(tabBtn.transform);

        // Always hide native crossed-swords sprite/icon graphics and render a crisp "助手" label in On/Off states.
        foreach (var spr in tabBtn.GetComponentsInChildren<UISprite>(true))
        {
            if (spr != null) spr.enabled = false;
        }

        var sprOn = fBocUiSpriteOn?.GetValue(tabBtn) as UISprite;
        var sprOff = fBocUiSpriteOff?.GetValue(tabBtn) as UISprite;
        if (sprOn != null) sprOn.enabled = false;
        if (sprOff != null) sprOff.enabled = false;

        var objOn = fBocObjOn?.GetValue(tabBtn) as GameObject;
        var objOff = fBocObjOff?.GetValue(tabBtn) as GameObject;

        HideIconImages(objOn?.transform);
        HideIconImages(objOff?.transform);

        if (objOn != null) AttachTabLabel(objOn.transform, refText, Color.white);
        if (objOff != null) AttachTabLabel(objOff.transform, refText, new Color(0.70f, 0.74f, 0.82f, 0.88f));
    }

    private static void HideBadgeChildren(Transform root)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child == root) continue;
            string n = child.name;
            if (n.IndexOf("Issue", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Red", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Dot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                n.IndexOf("Badge", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                child.gameObject.SetActive(false);
            }
        }
    }

    private static void HideIconImages(Transform? container)
    {
        if (container == null) return;
        foreach (var img in container.GetComponentsInChildren<Image>(true))
        {
            if (img == null) continue;
            string n = img.gameObject.name;
            if (IsBackgroundOrGlowName(n)) continue;
            img.enabled = false;
        }
    }

    private static bool IsBackgroundOrGlowName(string name)
    {
        return name.IndexOf("Glow", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Halo", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Light", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Select", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Focus", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Bg", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Back", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Frame", StringComparison.OrdinalIgnoreCase) >= 0 ||
               name.IndexOf("Shadow", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static void AttachTabLabel(Transform parent, TMP_Text refText, Color color)
    {
        var txt = CreateLabel(parent, refText, 21f, TextAlignmentOptions.Center, color);
        txt.text = "助手";
        txt.fontStyle = FontStyles.Bold;
        var rt = txt.rectTransform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(2f, 2f);
        rt.offsetMax = new Vector2(-2f, -2f);
    }

    private static string DescribeTabHierarchy(GameObject root)
    {
        var sb = new StringBuilder();
        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
        {
            if (sb.Length > 0) sb.Append("; ");
            sb.Append(t.name).Append('(');
            var comps = t.GetComponents<Component>();
            for (int i = 0; i < comps.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(comps[i] != null ? comps[i].GetType().Name : "null");
            }
            sb.Append(')');
            if (sb.Length > 360)
            {
                sb.Append("...");
                break;
            }
        }
        return sb.ToString();
    }

    private bool TryApplyBestAtlasSprite(UISprite? onSprite, UISprite? offSprite, params string[] names)
    {
        var atlas = (onSprite != null ? fUiSpriteAtlas?.GetValue(onSprite) as UnityEngine.U2D.SpriteAtlas : null)
                    ?? (offSprite != null ? fUiSpriteAtlas?.GetValue(offSprite) as UnityEngine.U2D.SpriteAtlas : null);
        if (atlas == null) return false;
        foreach (var name in names)
        {
            if (atlas.GetSprite(name) != null)
            {
                onSprite?.SetSprite(name);
                offSprite?.SetSprite(name);
                return true;
            }
        }
        return false;
    }

    private void TrySampleNativeCardBackground(DailySettlementUI ui, TabState state)
    {
        if (state.CardStyleSampled) return;
        var loop = fLoopSettlement?.GetValue(ui) as LoopScrollRect;
        if (loop == null) return;
        RectTransform? content = null;
        var fContent = typeof(LoopScrollRect).BaseType?.GetField("m_Content", AnyInstance);
        content = fContent?.GetValue(loop) as RectTransform;
        if (content == null || content.childCount == 0) return;

        var firstRow = content.GetChild(0);
        if (firstRow == null) return;
        Image? sampleImg = null;
        foreach (var img in firstRow.GetComponentsInChildren<Image>(true))
        {
            if (img != null && img.sprite != null && img.color.a > 0.05f &&
                img.rectTransform.rect.width > 400f && img.rectTransform.rect.height > 60f)
            {
                sampleImg = img;
                break;
            }
        }
        if (sampleImg == null) return;

        foreach (var target in state.CardBackgroundImages)
        {
            if (target == null) continue;
            target.sprite = sampleImg.sprite;
            target.type = sampleImg.type;
            target.color = sampleImg.color;
            target.material = sampleImg.material;
        }
        state.CardStyleSampled = true;
    }

    private void ActivatePluginTab(TabState state)
    {
        var ui = state.Ui;
        var tabDaily = fTabDaily?.GetValue(ui) as ButtonOnOffComponent;
        var tabShortcut = fTabShortcut?.GetValue(ui) as ButtonOnOffComponent;
        var goDaily = fGoDailyParent?.GetValue(ui) as GameObject;
        var goShortcut = fGoShortcutParent?.GetValue(ui) as GameObject;
        var titleText = fTextTitle?.GetValue(ui) as TMP_Text;
        var spriteTitle = fSpriteTitle?.GetValue(ui) as UISprite;

        if (state.Picker != null) UnityEngine.Object.Destroy(state.Picker);
        state.Picker = null;
        state.IsPluginTabActive = true;

        // Set current enum value to -1 so clicking tab 0 or tab 1 later passes the game's `currentTab != newTab` guard.
        bridge.DailyTabEnumField.SetValue(ui, Enum.ToObject(bridge.DailyTabEnumField.FieldType, -1));

        tabDaily?.Set(false);
        tabShortcut?.Set(false);
        state.TabButton.Set(true);

        if (goDaily != null) goDaily.SetActive(false);
        if (goShortcut != null) goShortcut.SetActive(false);
        state.PageRoot.SetActive(true);

        if (titleText != null) titleText.text = "日常插件助手";
        if (spriteTitle != null)
        {
            TryApplyBestAtlasSprite(spriteTitle, null,
                "icon_dailysettlement", "icon_reward", "icon_mission");
        }

        RefreshUiValues(state);
    }

    private void StartRunAll(TabState state)
    {
        if (state.Picker != null) return;
        if (runner.IsBusy)
        {
            SetStatus(state, "已有任务正在执行中，请稍候...");
            return;
        }

        var settings = getSettings();
        if (!DailyHelperPlanner.HasAnyTaskEnabled(settings))
        {
            SetStatus(state, "请先在上方至少启用一项任务配置");
            notify("请先在上方至少启用一项任务配置");
            return;
        }

        SetBulkButtonInteractable(state, false);
        startHostCoroutine(runner.RunAll(settings, s => SetStatus(state, s), msg => FinishTask(state, msg)));
    }

    private void FinishTask(TabState state, string summary)
    {
        if (state.PageRoot != null)
        {
            SetBulkButtonInteractable(state, true);
            SetStatus(state, summary);
            RefreshUiValues(state, keepStatus: true);
        }
        notify(summary);
    }

    private void SetStatus(TabState state, string text)
    {
        if (state.PageRoot != null && state.StatusText != null)
            state.StatusText.text = text;
    }

    private void SetBulkButtonInteractable(TabState state, bool enabled)
    {
        if (state.BulkRunButton == null) return;
        state.BulkRunButton.Set(enabled);
        foreach (var btn in state.BulkRunButton.GetComponentsInChildren<Button>(true))
        {
            if (btn != null) btn.interactable = enabled;
        }
    }

    private void RefreshEventEnergy(TabState state)
    {
        var user = bridge.GetUserDbInfo();
        state.EventEnergySubtitle.text = user == null || user.EventApFree < 0 || user.EventApStack < 0
            ? "免费 — / 储存 —；仅查看"
            : $"免费 {user.EventApFree} / 储存（含付费）{user.EventApStack}；仅查看";
    }

    private void RefreshUiValues(TabState state, bool keepStatus = false)
    {
        if (state.PageRoot == null) return;
        var snap = runner.BuildSnapshot();
        RefreshEventEnergy(state);
        var s = getSettings();

        RefreshTalk(state);
        // Row 1: Passes
        bool passEnabled = DailyHelperPlanner.IsPassTaskEnabled(s);
        if (state.PassSubtitle != null)
        {
            if (!s.PassEnabled)
                state.PassSubtitle.text = "已关闭";
            else if (!s.ClaimPassMissions && !s.ClaimPassRewards)
                state.PassSubtitle.text = "未启用任何通行证子项（请在右侧开启任务或奖励）";
            else if (snap.ClaimablePassCount > 0)
                state.PassSubtitle.text = $"当前生效 {snap.ActivePassCount} 个通行证，其中 {snap.ClaimablePassCount} 个有可领取任务/奖励";
            else
                state.PassSubtitle.text = $"生效 {snap.ActivePassCount} 个通行证 · 暂无待领";
        }
        UpdatePill(state.TogglePassEnabledBtn, s.PassEnabled, s.PassEnabled ? "启用: 开" : "启用: 关");
        UpdatePill(state.TogglePassMissionsBtn, s.ClaimPassMissions, s.ClaimPassMissions ? "领任务经验: 开" : "领任务经验: 关");
        UpdatePill(state.TogglePassRewardsBtn, s.ClaimPassRewards, s.ClaimPassRewards ? "领等级奖励: 开" : "领等级奖励: 关");

        // Row 2: Achievements
        bool achEnabled = DailyHelperPlanner.IsAchievementTaskEnabled(s);
        if (state.AchSubtitle != null)
        {
            if (!s.AchievementsEnabled)
                state.AchSubtitle.text = "已关闭";
            else if (!s.ClaimAchievements && !s.ClaimAchievementLevelRewards)
                state.AchSubtitle.text = "未启用任何成就子项（请在右侧开启成就或等级奖励）";
            else if (snap.TotalClaimableAchievements > 0)
                state.AchSubtitle.text = $"可领取：常规成就 {snap.ClaimableNormalAchievements} · 称号成就 {snap.ClaimableTitleAchievements} · 等级奖励 {snap.ClaimableAchievementLevels} 级";
            else
                state.AchSubtitle.text = "暂无待领成就";
        }
        UpdatePill(state.ToggleAchEnabledBtn, s.AchievementsEnabled, s.AchievementsEnabled ? "启用: 开" : "启用: 关");
        UpdatePill(state.ToggleAchClearBtn, s.ClaimAchievements, s.ClaimAchievements ? "常规/称号成就: 开" : "常规/称号成就: 关");
        UpdatePill(state.ToggleAchLevelsBtn, s.ClaimAchievementLevelRewards, s.ClaimAchievementLevelRewards ? "成就等级奖励: 开" : "成就等级奖励: 关");

        // Row 3: Background Arena
        bool arenaEnabled = DailyHelperPlanner.IsArenaTaskEnabled(s);
        state.ArenaSubtitle.text = snap.MirrorRunning ? "后台运行中"
            : $"鸡尾酒    免费 {snap.MirrorFreeTickets}   /   储存 {snap.MirrorPaidTickets}";
        state.GoldSubtitle.text = snap.ColosseumRunning ? "后台运行中"
            : $"入场券    免费 {snap.ColosseumFreeTickets}   /   储存 {snap.ColosseumPaidTickets}";
        state.Multiplier.text = $"鸡尾酒 {s.MirrorMultiplier}倍";
        state.MirrorCount.text = $"自动战斗 {s.MirrorBattles}次";
        state.GoldCount.text = $"自动战斗 {s.ColosseumBattles}次";
        UpdatePill(state.ToggleMirrorBtn, s.MirrorWarEnabled, s.MirrorWarEnabled ? "已启用" : "已关闭");
        UpdatePill(state.ToggleColosseumBtn, s.ColosseumEnabled, s.ColosseumEnabled ? "已启用" : "已关闭");
        UpdatePill(state.ToggleFreeOnlyBtn, s.ArenaFreeTicketsOnly, s.ArenaFreeTicketsOnly ? "两场通用 · 仅用免费券" : "两场通用 · 含付费券");

        if (!runner.IsBusy)
        {
            SetBulkButtonInteractable(state, DailyHelperPlanner.HasAnyTaskEnabled(s));
            if (!keepStatus)
            {
                var enabledNames = new List<string>(3);
                if (passEnabled) enabledNames.Add("通行证");
                if (achEnabled) enabledNames.Add("成就");
                if (arenaEnabled) enabledNames.Add("后台竞技场");
                SetStatus(state, enabledNames.Count > 0
                    ? $"已配置：{string.Join(" · ", enabledNames)}（点击右侧「一键完成以上任务」）"
                    : "未启用任何任务，请在上方开启配置");
            }
        }
    }

    private static void UpdatePill(Button? pill, bool isOn, string label)
    {
        if (pill == null) return;
        pill.targetGraphic.color = isOn ? new Color(0.87f, 0.85f, 0.80f) : new Color(0.22f, 0.23f, 0.25f);
        pill.GetComponentInChildren<TMP_Text>(true).color = isOn ? new Color(0.18f, 0.18f, 0.19f) : Color.white;
        pill.GetComponentInChildren<TMP_Text>(true).text = label;
    }

    private static bool IsInside(GameObject target, GameObject container)
        => target != null && container != null && (target == container || target.transform.IsChildOf(container.transform));
}
