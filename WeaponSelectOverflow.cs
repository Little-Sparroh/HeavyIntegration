using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;

namespace HeavyIntegration;

/// <summary>
/// Lays out heavy GearSlots into a vertical list and enables clipping + scroll
/// when content exceeds the visible area. Prefers an existing ScrollArea/ScrollBar
/// on the window; otherwise drives scroll with a lightweight helper.
/// </summary>
internal static class WeaponSelectOverflow
{
    private const float FallbackPadding = 10f;
    private const float TopPadding = 6f;
    private const float MinStepFactor = 0.5f;

    /// <summary>Original prefab content-parent position (X + baseline Y before align).</summary>
    private static readonly Dictionary<int, Vector2> PrefabRest = new Dictionary<int, Vector2>(4);

    private static RectTransform _boundContainer;
    private static float _boundMaxScroll;
    private static float _boundContentX;
    private static float _boundRestY;

    public static void Apply(WeaponSelectWindow window, List<GearSlot> slots, int activeCount)
    {
        if (window == null || slots == null || activeCount <= 0)
            return;

        GearSlot first = slots[0];
        if (first == null)
            return;

        var slotParent = first.transform.parent as RectTransform;
        if (slotParent == null)
            return;

        int parentId = slotParent.GetInstanceID();
        if (!PrefabRest.TryGetValue(parentId, out Vector2 prefabRest))
        {
            prefabRest = slotParent.anchoredPosition;
            PrefabRest[parentId] = prefabRest;
        }

        // Start from the prefab content position every open.
        slotParent.anchoredPosition = prefabRest;

        if (!TryMeasureLayout(slots, activeCount, out float originX, out float originY, out float stepY, out float slotHeight))
            return;

        var layoutGroup = slotParent.GetComponent<LayoutGroup>();
        if (layoutGroup != null)
            layoutGroup.enabled = false;

        float roughContentHeight = slotHeight + stepY * Mathf.Max(activeCount - 1, 0);
        RectTransform viewport = ResolveViewport(window, slotParent, roughContentHeight);
        if (viewport == null)
            viewport = window.transform as RectTransform;

        EnsureRectMask(viewport);

        for (int i = 0; i < activeCount; i++)
        {
            GearSlot slot = slots[i];
            if (slot == null)
                continue;

            var rt = slot.transform as RectTransform;
            if (rt == null)
                continue;

            rt.anchoredPosition = new Vector2(originX, originY - stepY * i);
            if (!slot.gameObject.activeSelf)
                slot.gameObject.SetActive(true);
        }

        Canvas.ForceUpdateCanvases();

        // Snap content so slot 0's top sits at the viewport top (measured in world space).
        Vector2 restPos = AlignFirstSlotToViewportTop(slots[0], slotParent, viewport, prefabRest.x);
        Canvas.ForceUpdateCanvases();

        float maxScroll = ComputeMaxScroll(slots, activeCount, viewport, slotParent, restPos);

        ScrollArea existingScroll = window.GetComponentInChildren<ScrollArea>(true);
        ScrollBar existingBar = existingScroll != null ? existingScroll.ScrollBar : null;
        if (existingBar == null)
            existingBar = window.GetComponentInChildren<ScrollBar>(true);

        if (existingScroll != null && existingBar != null)
        {
            try
            {
                existingScroll.ItemContainer = slotParent;
                Traverse.Create(existingScroll).Field("autoScrollContainer").SetValue(slotParent);

                existingBar.OnDrag.RemoveListener(OnExistingBarDrag);
                _boundContainer = slotParent;
                _boundMaxScroll = maxScroll;
                _boundContentX = restPos.x;
                _boundRestY = restPos.y;
                existingBar.OnDrag.AddListener(OnExistingBarDrag);

                if (maxScroll <= 0f)
                    existingBar.ScrollSpeed = 0f;
                else
                    existingBar.ScrollSpeed = 475f / maxScroll * 0.001f;

                slotParent.anchoredPosition = restPos;
                existingBar.SetScrollYNoInvoke(1f);
            }
            catch (Exception ex)
            {
                HeavyIntegrationPlugin.Log?.LogDebug($"ScrollArea wire failed: {ex.Message}");
                AttachFallbackDriver(window, viewport, slotParent, maxScroll, restPos);
            }
        }
        else
        {
            AttachFallbackDriver(window, viewport, slotParent, maxScroll, restPos);
        }

        EnsureRaycastTarget(viewport);
    }

    private static void OnExistingBarDrag(Vector2 value)
    {
        if (_boundContainer == null)
            return;

        // value.y 1 = top (rest), 0 = bottom (rest + maxScroll).
        float y = Mathf.LerpUnclamped(_boundRestY + _boundMaxScroll, _boundRestY, value.y);
        _boundContainer.anchoredPosition = new Vector2(_boundContentX, y);
    }

    private static bool TryMeasureLayout(
        List<GearSlot> slots,
        int activeCount,
        out float originX,
        out float originY,
        out float stepY,
        out float slotHeight)
    {
        originX = 0f;
        originY = 0f;
        stepY = 0f;
        slotHeight = 0f;

        var rt0 = slots[0].transform as RectTransform;
        if (rt0 == null)
            return false;

        originX = rt0.anchoredPosition.x;
        originY = rt0.anchoredPosition.y;
        slotHeight = Mathf.Max(rt0.rect.height, Mathf.Abs(rt0.sizeDelta.y));
        if (slotHeight < 1f)
            slotHeight = 80f;

        stepY = 0f;
        for (int i = 1; i < slots.Count && i < activeCount; i++)
        {
            if (slots[i] == null)
                continue;

            var rti = slots[i].transform as RectTransform;
            if (rti == null)
                continue;

            float dy = originY - rti.anchoredPosition.y;
            if (dy > slotHeight * MinStepFactor)
            {
                stepY = dy;
                break;
            }
        }

        if (stepY < 1f)
            stepY = slotHeight + FallbackPadding;

        return true;
    }

    /// <summary>
    /// Shift the content parent so the first slot's top edge lines up with the
    /// viewport's top edge (plus a small padding). Returns the aligned rest position.
    /// </summary>
    private static Vector2 AlignFirstSlotToViewportTop(
        GearSlot first,
        RectTransform slotParent,
        RectTransform viewport,
        float contentX)
    {
        Vector2 current = slotParent.anchoredPosition;
        current.x = contentX;
        slotParent.anchoredPosition = current;

        if (first == null || viewport == null || slotParent == viewport)
            return slotParent.anchoredPosition;

        var firstRt = first.transform as RectTransform;
        if (firstRt == null)
            return slotParent.anchoredPosition;

        Canvas.ForceUpdateCanvases();

        float slotTop = GetRectEdgeInOther(firstRt, viewport, top: true);
        float viewTop = viewport.rect.yMax - TopPadding;
        float delta = viewTop - slotTop;

        if (Mathf.Abs(delta) > 0.5f)
        {
            Vector3 worldSlotTop = firstRt.TransformPoint(new Vector3(firstRt.rect.center.x, firstRt.rect.yMax, 0f));
            Vector3 worldViewTop = viewport.TransformPoint(new Vector3(viewport.rect.center.x, viewport.rect.yMax - TopPadding, 0f));
            Vector3 worldDelta = worldViewTop - worldSlotTop;

            Vector3 parentUp = slotParent.up;
            float localDeltaY = Vector3.Dot(worldDelta, parentUp);

            float scaleY = slotParent.lossyScale.y;
            if (Mathf.Abs(scaleY) > 0.0001f)
                localDeltaY /= scaleY;

            current = slotParent.anchoredPosition;
            current.y += localDeltaY;
            current.x = contentX;
            slotParent.anchoredPosition = current;
        }

        return slotParent.anchoredPosition;
    }

    private static float GetRectEdgeInOther(RectTransform source, RectTransform other, bool top)
    {
        float edge = top ? source.rect.yMax : source.rect.yMin;
        Vector3 world = source.TransformPoint(new Vector3(source.rect.center.x, edge, 0f));
        return other.InverseTransformPoint(world).y;
    }

    private static float ComputeMaxScroll(
        List<GearSlot> slots,
        int activeCount,
        RectTransform viewport,
        RectTransform slotParent,
        Vector2 restPos)
    {
        if (viewport == null || slotParent == null || activeCount <= 0)
            return 0f;

        GearSlot last = null;
        for (int i = activeCount - 1; i >= 0; i--)
        {
            if (slots[i] != null && slots[i].gameObject != null && slots[i].gameObject.activeSelf)
            {
                last = slots[i];
                break;
            }
        }

        if (last == null)
            return 0f;

        var lastRt = last.transform as RectTransform;
        if (lastRt == null)
            return 0f;

        slotParent.anchoredPosition = restPos;
        Canvas.ForceUpdateCanvases();

        if (viewport == slotParent)
        {
            float h = Mathf.Max(lastRt.rect.height, Mathf.Abs(lastRt.sizeDelta.y), 1f);
            return Mathf.Max(0f - lastRt.anchoredPosition.y + h - viewport.rect.height + FallbackPadding, 0f);
        }

        float bottomLocal = GetRectEdgeInOther(lastRt, viewport, top: false);
        float overflow = viewport.rect.yMin - bottomLocal;
        return Mathf.Max(overflow + FallbackPadding, 0f);
    }

    private static RectTransform ResolveViewport(WeaponSelectWindow window, RectTransform slotParent, float contentHeight)
    {
        Transform t = slotParent;
        int depth = 0;
        while (t != null && depth < 10)
        {
            if (t is RectTransform rt
                && t != slotParent
                && rt.rect.height > 40f
                && (rt.GetComponent<RectMask2D>() != null || rt.GetComponent<Mask>() != null))
            {
                return rt;
            }

            if (t == window.transform)
                break;

            t = t.parent;
            depth++;
        }

        RectTransform best = null;
        t = slotParent.parent;
        depth = 0;
        while (t != null && depth < 8)
        {
            if (t is RectTransform rt && rt.rect.height > 40f)
            {
                if (contentHeight > 0f && rt.rect.height + 1f < contentHeight)
                    return rt;

                if (best == null)
                    best = rt;
            }

            if (t == window.transform)
                break;

            t = t.parent;
            depth++;
        }

        if (best != null)
            return best;

        return window.transform as RectTransform;
    }

    private static void EnsureRectMask(RectTransform viewport)
    {
        if (viewport == null)
            return;

        if (viewport.GetComponent<RectMask2D>() == null
            && viewport.GetComponent<Mask>() == null)
        {
            viewport.gameObject.AddComponent<RectMask2D>();
        }
    }

    private static void EnsureRaycastTarget(RectTransform viewport)
    {
        if (viewport == null)
            return;

        var graphic = viewport.GetComponent<Graphic>();
        if (graphic == null)
        {
            var img = viewport.gameObject.AddComponent<Image>();
            img.color = new Color(0f, 0f, 0f, 0f);
            img.raycastTarget = true;
        }
        else
        {
            graphic.raycastTarget = true;
        }
    }

    private static void AttachFallbackDriver(
        WeaponSelectWindow window,
        RectTransform viewport,
        RectTransform content,
        float maxScroll,
        Vector2 restPos)
    {
        var driver = window.GetComponent<WeaponSelectScrollDriver>();
        if (driver == null)
            driver = window.gameObject.AddComponent<WeaponSelectScrollDriver>();

        driver.Configure(viewport, content, maxScroll, restPos);
    }
}
