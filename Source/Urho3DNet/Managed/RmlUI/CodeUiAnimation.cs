// This work is licensed under the terms of the MIT license.
#nullable enable
using System;
using System.Runtime.InteropServices;

namespace Urho3DNet.FlexUI
{
    public enum UiEasing { Linear, EaseIn, EaseOut, EaseInOut }

    public abstract partial class UiNode
    {
        private float _scale = 1;
        private float _rotation;
        private Vector2 _translation;
        private float? _hoverScale;
        private float? _pressedScale;
        private float _transitionDuration;
        private UiEasing _transitionEasing = UiEasing.EaseOut;
        private bool _hasTypedTransform;

        /// <summary>Target opacity. RmlUi computes the intermediate values during transitions.</summary>
        public float Opacity
        {
            get => GetNumber("opacity", 1);
            set { ValidateOpacity(value); SetNumber("opacity", value); }
        }

        public float EffectiveOpacity
        {
            get
            {
                if (Document == null) return Opacity;
                UiDocument.Check(UiNative.GetOpacity(Document.Handle, NativeId, out float opacity), "read opacity");
                return opacity;
            }
        }

        public float Scale
        {
            get => _scale;
            set { ValidateScale(value); _scale = value; _hasTypedTransform = true; UpdateStateTransform(); }
        }

        public Vector2 Translation
        {
            get => _translation;
            set { Format(value.X); Format(value.Y); _translation = value; _hasTypedTransform = true; UpdateStateTransform(); }
        }

        /// <summary>Rotation in degrees about the control's transform origin.</summary>
        public float Rotation
        {
            get => _rotation;
            set { Format(value); _rotation = value; _hasTypedTransform = true; UpdateStateTransform(); }
        }

        public float? HoverScale
        {
            get => _hoverScale;
            set { if (value.HasValue) ValidateScale(value.Value); _hoverScale = value; _hasTypedTransform = true; UpdateStateTransform(); }
        }

        public float? PressedScale
        {
            get => _pressedScale;
            set { if (value.HasValue) ValidateScale(value.Value); _pressedScale = value; _hasTypedTransform = true; UpdateStateTransform(); }
        }

        /// <summary>Seconds for opacity, transform and background-color changes. Zero disables transitions.</summary>
        public float TransitionDuration
        {
            get => _transitionDuration;
            set { ValidateDuration(value); _transitionDuration = value; }
        }

        public UiEasing TransitionEasing
        {
            get => _transitionEasing;
            set { EasingName(value); _transitionEasing = value; }
        }

        public void FadeIn(float duration, UiEasing easing = UiEasing.EaseOut)
        {
            ValidateDuration(duration);
            EasingName(easing);
            Visible = true;
            AnimateOpacity(1, duration, easing, 0);
        }

        /// <summary>Animate opacity to zero. The control remains in the layout until it is hidden.</summary>
        public void FadeOut(float duration, UiEasing easing = UiEasing.EaseOut) => AnimateOpacity(0, duration, easing);

        public void AnimateOpacity(float opacity, float duration, UiEasing easing = UiEasing.EaseOut, float? from = null)
        {
            ValidateOpacity(opacity);
            ValidateDuration(duration);
            EasingName(easing);
            if (from.HasValue) ValidateOpacity(from.Value);
            if (Document == null || duration == 0)
            {
                Opacity = opacity;
                return;
            }
            UiDocument.Check(UiNative.AnimateOpacity(Document.Handle, NativeId, opacity, duration, (int)easing,
                from.HasValue ? 1 : 0, from.GetValueOrDefault()), "animate opacity");
            _styles["opacity"] = Format(opacity);
        }

        private void ApplyVisualProperty(string name, string? value, bool animate = true)
        {
            if (Document == null) return;
            // RmlUi's CSS transition detector tracks matched stylesheet changes.
            // Code-first setters use inline properties, so start native tweens explicitly.
            if (animate && value != null && _transitionDuration > 0 &&
                (name == "opacity" || name == "transform" || name == "background-color"))
            {
                UiDocument.Check(UiNative.AnimateProperty(Document.Handle, NativeId, name, value,
                    _transitionDuration, (int)_transitionEasing), "transition " + name);
            }
            else
                UiDocument.Check(UiNative.SetProperty(Document.Handle, NativeId, name, value), "set style " + name);
        }

        private void UpdateStateTransform()
        {
            if (!_hasTypedTransform) return;
            // State scales are multipliers of the control's base scale.
            float scale = _scale * (Enabled && IsPressed && _pressedScale.HasValue ? _pressedScale.Value :
                Enabled && IsHovered && _hoverScale.HasValue ? _hoverScale.Value : 1);
            SetStyle("transform", "translate(" + Format(_translation.X) + "px, " + Format(_translation.Y) +
                "px) rotate(" + Format(_rotation) + "deg) scale(" + Format(scale) + ")");
        }

        private static string EasingName(UiEasing easing) => easing switch
        {
            UiEasing.Linear => "linear-out",
            UiEasing.EaseIn => "cubic-in",
            UiEasing.EaseOut => "cubic-out",
            UiEasing.EaseInOut => "cubic-in-out",
            _ => throw new ArgumentOutOfRangeException(nameof(easing))
        };

        private static void ValidateOpacity(float value)
        {
            if (!(value >= 0 && value <= 1)) throw new ArgumentOutOfRangeException(nameof(value));
        }

        private static void ValidateScale(float value)
        {
            if (!(value >= 0) || float.IsInfinity(value)) throw new ArgumentOutOfRangeException(nameof(value));
        }

        private static void ValidateDuration(float value)
        {
            if (!(value >= 0) || float.IsInfinity(value)) throw new ArgumentOutOfRangeException(nameof(value));
        }
    }

    internal static partial class UiNative
    {
        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_GetOpacity")]
        internal static extern int GetOpacity(IntPtr owner, [MarshalAs(UnmanagedType.LPUTF8Str)] string id, out float opacity);

        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_AnimateOpacity")]
        internal static extern int AnimateOpacity(IntPtr owner, [MarshalAs(UnmanagedType.LPUTF8Str)] string id,
            float opacity, float duration, int easing, int hasStart, float start);

        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_AnimateProperty")]
        internal static extern int AnimateProperty(IntPtr owner, [MarshalAs(UnmanagedType.LPUTF8Str)] string id,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string value,
            float duration, int easing);
    }
}
