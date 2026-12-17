using System;
using System.Collections.Generic;

namespace BD2DailyHelper;

// Unity-independent geometry so narrow, wide, and custom text widths can be tested.
internal static class TaskCardLayout
{
    internal const float Padding = 18f;
    internal const float Gap = 8f;
    internal const float ControlHeight = 44f;
    internal const float HeaderHeight = 82f;
    internal readonly struct Slot
    {
        internal readonly float X, Y, Width;
        internal Slot(float x, float y, float width) { X = x; Y = y; Width = width; }
    }

    internal readonly struct Plan
    {
        internal readonly float TextWidth, Height;
        internal readonly Slot[] Slots;
        internal Plan(float textWidth, float height, Slot[] slots)
        {
            TextWidth = textWidth; Height = height; Slots = slots;
        }
    }

    internal static Plan Arrange(float width, IReadOnlyList<float> preferred)
    {
        float inner = Math.Max(0f, width - 2 * Padding);
        float used = 0f;
        foreach (float item in preferred) used += item;
        used += Gap * Math.Max(0, preferred.Count - 1);
        bool split = used + 260f + Gap <= inner;
        var slots = new Slot[preferred.Count];
        if (split)
        {
            float x = Padding + inner - used;
            for (int i = 0; i < preferred.Count; i++)
            {
                slots[i] = new Slot(x, (100f - ControlHeight) / 2f, preferred[i]);
                x += preferred[i] + Gap;
            }
            return new Plan(inner - used - Gap, 100f, slots);
        }

        float rowX = 0f, rowY = HeaderHeight;
        for (int i = 0; i < preferred.Count; i++)
        {
            float w = Math.Min(inner, preferred[i]);
            if (rowX > 0 && rowX + w > inner + 0.01f)
            {
                rowX = 0f;
                rowY += ControlHeight + Gap;
            }
            slots[i] = new Slot(Padding + rowX, rowY, w);
            rowX += w + Gap;
        }
        return new Plan(inner, rowY + (preferred.Count == 0 ? 0f : ControlHeight) + Padding, slots);
    }
}
