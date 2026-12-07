// This work is licensed under the terms of the MIT license.
#nullable enable
using System;

namespace Urho3DNet.FlexUI
{
    /// <summary>Share a set of control defaults. Applying a style copies its values into a control.</summary>
    public sealed class UiStyle
    {
        public float? Width { get; set; }
        public float? Height { get; set; }
        public float? MinWidth { get; set; }
        public float? MinHeight { get; set; }
        public float? Padding { get; set; }
        public float? Margin { get; set; }
        public float? CornerRadius { get; set; }
        public float? BorderThickness { get; set; }
        public float? FontSize { get; set; }
        public float? FlexGrow { get; set; }
        public float? FlexShrink { get; set; }
        public string? BackgroundColor { get; set; }
        public string? BorderColor { get; set; }
        public string? TextColor { get; set; }
        public string? FontFamily { get; set; }
        public string? HoverColor { get; set; }
        public string? PressedColor { get; set; }
        public string? DisabledColor { get; set; }
        public float? Opacity { get; set; }
        public float? Scale { get; set; }
        public float? HoverScale { get; set; }
        public float? PressedScale { get; set; }
        public float? TransitionDuration { get; set; }
        public UiEasing? TransitionEasing { get; set; }

        public void Apply(UiNode node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            if (Width.HasValue) node.Width = Width;
            if (Height.HasValue) node.Height = Height;
            if (MinWidth.HasValue) node.MinWidth = MinWidth;
            if (MinHeight.HasValue) node.MinHeight = MinHeight;
            if (Padding.HasValue) node.Padding = Padding.Value;
            if (Margin.HasValue) node.Margin = Margin.Value;
            if (CornerRadius.HasValue) node.CornerRadius = CornerRadius.Value;
            if (BorderThickness.HasValue) node.BorderThickness = BorderThickness.Value;
            if (FontSize.HasValue) node.FontSize = FontSize;
            if (FlexGrow.HasValue) node.FlexGrow = FlexGrow.Value;
            if (FlexShrink.HasValue) node.FlexShrink = FlexShrink.Value;
            if (BackgroundColor != null) node.BackgroundColor = BackgroundColor;
            if (BorderColor != null) node.BorderColor = BorderColor;
            if (TextColor != null) node.TextColor = TextColor;
            if (FontFamily != null) node.FontFamily = FontFamily;
            if (HoverColor != null) node.HoverColor = HoverColor;
            if (PressedColor != null) node.PressedColor = PressedColor;
            if (DisabledColor != null) node.DisabledColor = DisabledColor;
            if (Opacity.HasValue) node.Opacity = Opacity.Value;
            if (Scale.HasValue) node.Scale = Scale.Value;
            if (HoverScale.HasValue) node.HoverScale = HoverScale;
            if (PressedScale.HasValue) node.PressedScale = PressedScale;
            if (TransitionEasing.HasValue) node.TransitionEasing = TransitionEasing.Value;
            if (TransitionDuration.HasValue) node.TransitionDuration = TransitionDuration.Value;
        }
    }
}
