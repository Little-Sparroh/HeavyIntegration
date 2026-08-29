using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace HeavyIntegration;

/// <summary>
/// Fallback scroll when the heavy-select prefab has no ScrollArea/ScrollBar.
/// Mirrors ScrollArea wheel / stick behaviour against a content RectTransform.
/// Scroll offset is relative to the prefab rest position (top = rest, bottom = rest + max).
/// </summary>
internal sealed class WeaponSelectScrollDriver : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    private RectTransform _viewport;
    private RectTransform _content;
    private float _maxScroll;
    private float _contentX;
    private float _restY;
    private float _normalized = 1f;
    private bool _hovering;
    private Action<InputAction.CallbackContext> _onScrollCallback;

    public void Configure(RectTransform viewport, RectTransform content, float maxScroll, Vector2 restPos)
    {
        _viewport = viewport;
        _content = content;
        _maxScroll = Mathf.Max(0f, maxScroll);
        _contentX = restPos.x;
        _restY = restPos.y;
        _normalized = 1f;
        ApplyPosition();

        if (_viewport != null)
        {
            var proxy = _viewport.GetComponent<WeaponSelectScrollViewportProxy>();
            if (proxy == null)
                proxy = _viewport.gameObject.AddComponent<WeaponSelectScrollViewportProxy>();
            proxy.Bind(this);
        }
    }

    public void OnPointerEnter(PointerEventData eventData) => SetHovering(true);

    public void OnPointerExit(PointerEventData eventData) => SetHovering(false);

    internal void SetHovering(bool hovering)
    {
        if (_hovering == hovering)
            return;

        _hovering = hovering;
        EnsureScrollCallback();

        if (_hovering)
            PlayerInput.Controls.Menu.ScrollWheel.performed += _onScrollCallback;
        else
            PlayerInput.Controls.Menu.ScrollWheel.performed -= _onScrollCallback;
    }

    private void OnDisable()
    {
        if (_onScrollCallback != null)
            PlayerInput.Controls.Menu.ScrollWheel.performed -= _onScrollCallback;
        _hovering = false;
    }

    private void OnDestroy()
    {
        if (_onScrollCallback != null)
        {
            try
            {
                PlayerInput.Controls.Menu.ScrollWheel.performed -= _onScrollCallback;
            }
            catch
            {
                // Input may already be torn down.
            }
        }
    }

    private void EnsureScrollCallback()
    {
        if (_onScrollCallback == null)
            _onScrollCallback = OnScrollPerformed;
    }

    private void OnScrollPerformed(InputAction.CallbackContext context)
    {
        if (!_hovering || _maxScroll <= 0f)
            return;

        if (PlayerInput.Device != PlayerInput.DeviceType.KeyboardMouse)
            return;

        Vector2 delta = context.ReadValue<Vector2>() * 120f;
        float speed = 475f / _maxScroll * 0.001f;
        _normalized = Mathf.Clamp01(_normalized + delta.y * speed);
        ApplyPosition();
    }

    private void Update()
    {
        if (!_hovering || _maxScroll <= 0f)
            return;

        if (PlayerInput.Device == PlayerInput.DeviceType.KeyboardMouse)
            return;

        Vector2 vector = PlayerInput.Controls.Menu.ScrollWheel.ReadValue<Vector2>();
        if (vector == default)
            return;

        Vector2 delta = vector * (Time.unscaledDeltaTime * 1000f * 120f);
        float speed = 475f / _maxScroll * 0.001f;
        _normalized = Mathf.Clamp01(_normalized + delta.y * speed);
        ApplyPosition();
    }

    private void ApplyPosition()
    {
        if (_content == null)
            return;

        // normalized 1 = top (rest), 0 = bottom (rest + maxScroll).
        float y = _maxScroll <= 0f
            ? _restY
            : Mathf.LerpUnclamped(_restY + _maxScroll, _restY, _normalized);

        _content.anchoredPosition = new Vector2(_contentX, y);
    }
}

/// <summary>
/// Forwards pointer enter/exit from the viewport graphic to the window driver
/// (driver may live on the window root, not the viewport).
/// </summary>
internal sealed class WeaponSelectScrollViewportProxy : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    private WeaponSelectScrollDriver _driver;

    public void Bind(WeaponSelectScrollDriver driver) => _driver = driver;

    public void OnPointerEnter(PointerEventData eventData) => _driver?.SetHovering(true);

    public void OnPointerExit(PointerEventData eventData) => _driver?.SetHovering(false);

    private void OnDisable() => _driver?.SetHovering(false);
}
