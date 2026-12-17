using System;
using UnityEngine;
using UnityEngine.UI;

namespace BD2DailyHelper;

internal sealed class ResponsiveTaskCard : MonoBehaviour
{
    private RectTransform card = null!;
    private RectTransform title = null!;
    private RectTransform subtitle = null!;
    private RectTransform bar = null!;
    private LayoutElement layout = null!;
    private float lastWidth = -1f;
    private int lastCount = -1;

    internal void Setup(RectTransform titleRect, RectTransform subtitleRect, RectTransform controls, LayoutElement element)
    {
        card = GetComponent<RectTransform>();
        title = titleRect;
        subtitle = subtitleRect;
        bar = controls;
        layout = element;
        bar.anchorMin = Vector2.zero;
        bar.anchorMax = Vector2.one;
        bar.offsetMin = bar.offsetMax = Vector2.zero;
    }

    private void LateUpdate()
    {
        if (card == null) return;
        float width = card.rect.width;
        int count = bar.childCount;
        if (width < 1f || (Math.Abs(width - lastWidth) < 0.25f && count == lastCount)) return;
        lastWidth = width;
        lastCount = count;
        var preferred = new float[count];
        for (int i = 0; i < count; i++)
        {
            var child = (RectTransform)bar.GetChild(i);
            var item = child.GetComponent<LayoutElement>();
            preferred[i] = item != null && item.preferredWidth > 0f ? item.preferredWidth : child.sizeDelta.x;
        }

        var result = TaskCardLayout.Arrange(width, preferred);
        Place(title, TaskCardLayout.Padding, 11f, result.TextWidth, 30f);
        Place(subtitle, TaskCardLayout.Padding, 43f, result.TextWidth, 36f);
        for (int i = 0; i < count; i++)
        {
            var item = result.Slots[i];
            Place((RectTransform)bar.GetChild(i), item.X, item.Y, item.Width, TaskCardLayout.ControlHeight);
        }
        layout.minHeight = layout.preferredHeight = result.Height;
        LayoutRebuilder.MarkLayoutForRebuild(card);
    }

    private static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
        rect.anchoredPosition = new Vector2(x, -y);
        rect.sizeDelta = new Vector2(width, height);
    }
}
