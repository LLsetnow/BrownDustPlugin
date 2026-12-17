using System;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace BD2DailyHelper;

internal sealed partial class DailySettlementTabInjector
{
    private void BuildTalkRow(TabState state, RectTransform parent, TMP_Text font)
    {
        CreateTaskConfigRow(state, parent, font, "快速谈心", out _, out state.TalkHint, out var bar);
        for (int i = 0; i < 3; i++)
        {
            int slot = i;
            var button = CreateConfigPill(bar, font, "", 210f);
            state.TalkSlots[i] = button;
            button.onClick.AddListener(() => OpenTalkPicker(state, state.PageRoot.GetComponent<RectTransform>(), font, slot));
        }
        state.TalkStart = CreateConfigPill(bar, font, "", 130f);
        state.TalkStart.onClick.AddListener(() =>
        {
            if (runner.IsBusy || state.Picker != null) return;
            try
            {
                var choices = state.SelectedTalks.OfType<TalkChoice>().ToArray();
                var available = bridge.TalkRoster().Where(c => c.Reason.Length == 0).ToList();
                if (!DailyHelperPlanner.ValidTalkTeam(choices.Select(c => c.Character).ToArray(),
                    bridge.GetUserDbInfo()?.FriendshipApFree ?? 0) ||
                    choices.Any(c => !available.Any(a => a.Id == c.Id && a.Character == c.Character)))
                {
                    SetStatus(state, "请确认三位角色均可快速谈心且免费次数不少于 3 次");
                    return;
                }
                SetBulkButtonInteractable(state, false);
                state.TalkStart.interactable = false;
                startHostCoroutine(runner.RunTalks(choices, msg => SetStatus(state, msg), msg =>
                {
                    Array.Clear(state.SelectedTalks, 0, 3);
                    FinishTask(state, msg);
                }));
            }
            catch (Exception ex) { logger.LogWarning(ex); SetStatus(state, "无法读取谈心信息"); }
        });
    }

    private void RefreshTalk(TabState state)
    {
        int free = bridge.GetUserDbInfo()?.FriendshipApFree ?? 0;
        var ids = state.SelectedTalks.OfType<TalkChoice>().Select(c => c.Character).ToArray();
        state.TalkHint.text = $"已选 {ids.Length}/3   ·   剩余免费次数 {free}   ·   单独执行";
        for (int i = 0; i < 3; i++)
            UpdatePill(state.TalkSlots[i], state.SelectedTalks[i] != null, (state.SelectedTalks[i]?.Caption ?? $"选择角色 {i + 1}") + "  ▼");
        bool ready = !runner.IsBusy && DailyHelperPlanner.ValidTalkTeam(ids, free);
        UpdatePill(state.TalkStart, ready, "开始谈心");
        state.TalkStart.interactable = ready;
    }

    private void OpenTalkPicker(TabState state, RectTransform host, TMP_Text font, int slot)
    {
        if (runner.IsBusy || state.Picker != null) return;
        try
        {
            var candidates = bridge.TalkRoster();
            foreach (var c in candidates)
                if (state.SelectedTalks.Where((_, i) => i != slot).Any(t => t?.Character == c.Character))
                    c.Reason = "其他位置已选";
            candidates = candidates.OrderBy(c => c.Reason.Length != 0).ToList();
            int count = candidates.Count(c => c.Reason.Length == 0);
            logger.LogInfo($"Talk dropdown: {count}/{candidates.Count} eligible");

            var panel = new GameObject("TalkDropdown", typeof(RectTransform), typeof(LayoutElement), typeof(Image), typeof(Button));
            state.Picker = panel;
            panel.GetComponent<LayoutElement>().ignoreLayout = true;
            panel.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.12f);
            var rt = panel.GetComponent<RectTransform>();
            rt.SetParent(host, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            void Close()
            {
                UnityEngine.Object.Destroy(panel);
                state.Picker = null;
                RefreshTalk(state);
            }
            panel.GetComponent<Button>().onClick.AddListener(Close);
            RectTransform Box(string name, Transform parent)
            {
                var box = new GameObject(name, typeof(RectTransform), typeof(Image));
                box.GetComponent<Image>().color = new Color(0.12f, 0.14f, 0.18f, 1f);
                var rect = box.GetComponent<RectTransform>();
                rect.SetParent(parent, false);
                return rect;
            }

            Canvas.ForceUpdateCanvases();
            var anchor = state.TalkSlots[slot].GetComponent<RectTransform>();
            var center = host.InverseTransformPoint(anchor.TransformPoint(anchor.rect.center));
            float x = center.x - host.rect.xMin;
            float y = Mathf.Clamp(center.y - host.rect.yMin, 0f, host.rect.height);
            float width = Mathf.Min(560f, host.rect.width);
            bool above = y > host.rect.height / 2f;
            float edge = anchor.rect.height / 2f + 5f;
            float height = Mathf.Min(422f, Mathf.Max(0f, (above ? y : host.rect.height - y) - edge));
            if (width < 100f || height < 100f)
            {
                Close();
                return;
            }
            var menu = Box("Choices", rt);
            menu.anchorMin = menu.anchorMax = Vector2.zero;
            menu.pivot = new Vector2(0.5f, above ? 0f : 1f);
            menu.sizeDelta = new Vector2(width, height);
            menu.anchoredPosition = new Vector2(Mathf.Clamp(x, width/2, host.rect.width-width/2), y + (above ? edge : -edge));
            var clear = CreateConfigPill(menu, font, "", width - 8);
            clear.GetComponent<RectTransform>().anchoredPosition = new Vector2(width/2, height/2 - 25);
            UpdatePill(clear, true, $"可谈心 {count} / 共 {candidates.Count}     ·     清空位置 {slot + 1}");
            clear.onClick.AddListener(() => { state.SelectedTalks[slot] = null; Close(); });

            var view = Box("Viewport", menu);
            view.anchorMin = Vector2.zero;
            view.anchorMax = Vector2.one;
            view.offsetMin = new Vector2(4, 4);
            view.offsetMax = new Vector2(-4, -50);
            view.gameObject.AddComponent<RectMask2D>();
            var scroll = view.gameObject.AddComponent<ScrollRect>();
            var content = Box("Options", view);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(0.5f, 1);
            content.anchoredPosition = Vector2.zero;
            content.sizeDelta = new Vector2(0, candidates.Count * 52f);
            scroll.viewport = view;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.scrollSensitivity = 42f;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            int index = 0;
            foreach (var c in candidates)
            {
                var item = CreateConfigPill(content, font, "", width - 8);
                var rect = item.GetComponent<RectTransform>();
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1);
                rect.sizeDelta = new Vector2(width - 8, 50f);
                rect.anchoredPosition = new Vector2(0, -26 - 52 * index++);
                string title = c.Level > 0 ? c.Caption : c.Name;
                UpdatePill(item, state.SelectedTalks[slot]?.Id == c.Id,
                    title + "    " + c.Outfit + (c.Reason.Length > 0 ? "   ·   " + c.Reason : ""));
                item.interactable = c.Reason.Length == 0;
                if (!item.interactable) item.GetComponentInChildren<TMP_Text>().color = new Color(0.66f, 0.68f, 0.71f);
                item.onClick.AddListener(() => { state.SelectedTalks[slot] = c; Close(); });
            }
            scroll.verticalNormalizedPosition = 1f;
        }
        catch (Exception ex)
        {
            if (state.Picker != null) UnityEngine.Object.Destroy(state.Picker);
            state.Picker = null;
            logger.LogWarning(ex);
            notify("无法读取可谈心角色");
        }
    }
}
