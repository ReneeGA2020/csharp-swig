// This work is licensed under the terms of the MIT license.
#nullable enable
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;

namespace Urho3DNet.FlexUI
{
    public enum FlexDirection { Row, Column, RowReverse, ColumnReverse }
    public enum FlexAlign { Stretch, Start, Center, End, Baseline }
    public enum FlexJustify { Start, Center, End, SpaceBetween, SpaceAround, SpaceEvenly }

    /// <summary>A control can be configured before it is added to a native document.</summary>
    public abstract partial class UiNode
    {
        private readonly Dictionary<string, string> _styles = new Dictionary<string, string>();
        private readonly Dictionary<string, string> _attributes = new Dictionary<string, string>();
        private readonly string _display;
        private bool _visible = true;
        private bool _recycled;
        private bool _enabled = true;
        private readonly HashSet<int> _pressedPointers = new HashSet<int>();
        private readonly HashSet<int> _hoverPointers = new HashSet<int>();
        private string? _hoverColor;
        private string? _pressedColor;
        private string? _disabledColor;
        private string? _appliedBackground;
        private bool _backgroundApplied;

        internal string Tag { get; }
        internal string NativeId { get; set; } = "";
        internal UiDocument? Document { get; set; }
        internal virtual IReadOnlyList<UiNode> ChildNodes => Array.Empty<UiNode>();
        public FlexPanel? Parent { get; internal set; }
        /// <summary>Position in the native UI canvas after layout.</summary>
        public Vector2? AbsolutePosition
        {
            get
            {
                if (Document == null) return null;
                return UiNative.GetOffset(Document.Handle, NativeId, out var x, out var y) != 0
                    ? new Vector2(x, y) : (Vector2?)null;
            }
        }

        protected UiNode(string tag, string display = "block")
        {
            Tag = tag;
            _display = display;
            SetStyle("display", display);
        }

        public float? Width { get => GetLength("width"); set => SetLength("width", value); }
        public float? Height { get => GetLength("height"); set => SetLength("height", value); }
        public float? MinWidth { get => GetLength("min-width"); set => SetLength("min-width", value); }
        public float? MinHeight { get => GetLength("min-height"); set => SetLength("min-height", value); }
        public float Padding { get => GetLength("padding") ?? 0; set => SetLength("padding", value); }
        public float Margin { get => GetLength("margin") ?? 0; set => SetLength("margin", value); }
        public float CornerRadius { get => GetLength("border-radius") ?? 0; set => SetLength("border-radius", value); }
        public float? FontSize { get => GetLength("font-size"); set => SetLength("font-size", value); }
        public float FlexGrow { get => GetNumber("flex-grow", 0); set => SetNumber("flex-grow", value); }
        public float FlexShrink { get => GetNumber("flex-shrink", 1); set => SetNumber("flex-shrink", value); }
        public string? BackgroundColor { get => GetStyle("background-color"); set => SetStyle("background-color", value); }
        public string? TextColor { get => GetStyle("color"); set => SetStyle("color", value); }
        public string? FontFamily { get => GetStyle("font-family"); set => SetStyle("font-family", value); }
        public string? BorderColor { get => GetStyle("border-color"); set => SetStyle("border-color", value); }
        public float BorderThickness
        {
            get => GetLength("border-width") ?? 0;
            set => SetLength("border-width", value);
        }
        public bool IsPressed => _pressedPointers.Count != 0;
        public bool IsHovered => _hoverPointers.Count != 0;
        public string? HoverColor { get => _hoverColor; set { _hoverColor = value; UpdateBackground(); } }
        public string? PressedColor { get => _pressedColor; set { _pressedColor = value; UpdateBackground(); } }
        public string? DisabledColor { get => _disabledColor; set { _disabledColor = value; UpdateBackground(); } }
        public string? ClassName { get => GetAttribute("class"); set => SetAttribute("class", value); }

        public bool Visible
        {
            get => _visible && !_recycled;
            set { SetStyle("display", value ? _display : "none"); _visible = value; if (!value) Document?.CancelInvalidPointers(); }
        }

        internal void SetRecycled(bool recycled)
        {
            if (_recycled == recycled) return;
            if (Document != null)
                UiDocument.Check(UiNative.SetProperty(Document.Handle, NativeId, "display",
                    recycled ? "none" : GetStyle("display")), "change pooled control visibility");
            _recycled = recycled;
            if (recycled) Document?.CancelInvalidPointers();
        }

        public bool Enabled
        {
            get => _enabled;
            set { SetAttribute("disabled", value ? null : "disabled"); _enabled = value; if (!value) Document?.CancelInvalidPointers(); UpdateBackground(); UpdateStateTransform(); }
        }

        public event Action? Click;
        public event Action<UiPointerEvent>? Pointer;
        public bool BlocksPointer { get; set; }
        internal bool ReceivesPointer => BlocksPointer || Click != null || Pointer != null;
        internal void DispatchPointer(UiPointerEvent pointer)
        {
            bool changed = false;
            switch (pointer.Kind)
            {
                case UiPointerKind.Down: changed = _pressedPointers.Add(pointer.PointerId); break;
                case UiPointerKind.Up:
                case UiPointerKind.Cancel:
                case UiPointerKind.LostCapture: changed = _pressedPointers.Remove(pointer.PointerId); break;
                case UiPointerKind.Enter: changed = _hoverPointers.Add(pointer.PointerId); break;
                case UiPointerKind.Leave: changed = _hoverPointers.Remove(pointer.PointerId); break;
            }
            if (changed) { UpdateBackground(); UpdateStateTransform(); }
            Pointer?.Invoke(pointer);
        }

        internal void ResetPointerStyle()
        {
            _pressedPointers.Clear();
            _hoverPointers.Clear();
            _backgroundApplied = false;
        }

        public void ApplyStyle(UiStyle style) => style.Apply(this);

        private string? ResolveBackground(string? normal) => !_enabled && _disabledColor != null ? _disabledColor
            : IsPressed && _pressedColor != null ? _pressedColor : IsHovered && _hoverColor != null ? _hoverColor : normal;

        private void UpdateBackground(bool animate = true)
        {
            ApplyBackground(ResolveBackground(BackgroundColor), animate);
        }

        private void ApplyBackground(string? color, bool animate)
        {
            if (Document == null || (_backgroundApplied && color == _appliedBackground)) return;
            ApplyVisualProperty("background-color", color, animate);
            _backgroundApplied = true;
            _appliedBackground = color;
        }

        /// <summary>Set any RmlUi CSS property, including percentages and advanced effects.</summary>
        public void SetStyle(string name, string? value)
        {
            if (GetStyle(name) == value) return;
            if (Document != null)
            {
                string? nativeValue = name == "background-color" ? ResolveBackground(value) : value;
                if (_recycled && name == "display") nativeValue = "none";
                if (name == "background-color") ApplyBackground(nativeValue, true);
                else ApplyVisualProperty(name, nativeValue);
            }
            if (value == null)
                _styles.Remove(name);
            else
                _styles[name] = value;
        }

        public string? GetStyle(string name) => _styles.TryGetValue(name, out var value) ? value : null;

        /// <summary>Set an element attribute. The document manages native element IDs.</summary>
        public void SetAttribute(string name, string? value)
        {
            if (string.Equals(name, "id", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Element IDs are managed by the document.", nameof(name));
            if (Document != null)
                UiDocument.Check(UiNative.SetAttribute(Document.Handle, NativeId, name, value), "set attribute " + name);
            if (value == null)
                _attributes.Remove(name);
            else
                _attributes[name] = value;
        }

        public string? GetAttribute(string name) => _attributes.TryGetValue(name, out var value) ? value : null;

        internal virtual void Apply()
        {
            foreach (var style in _styles)
                UiDocument.Check(UiNative.SetProperty(Document!.Handle, NativeId, style.Key, style.Value), "set style " + style.Key);
            if (_recycled)
                UiDocument.Check(UiNative.SetProperty(Document!.Handle, NativeId, "display", "none"), "hide pooled control");
            foreach (var attribute in _attributes)
                UiDocument.Check(UiNative.SetAttribute(Document!.Handle, NativeId, attribute.Key, attribute.Value), "set attribute " + attribute.Key);
            UpdateBackground(false);
            UpdateStateTransform();
        }

        internal bool DispatchClick()
        {
            for (UiNode? node = this; node != null; node = node.Parent)
                if (!node.Enabled || !node.Visible)
                    return true;
            if (Click == null)
                return false;
            Click.Invoke();
            return true;
        }

        protected void SetLength(string name, float? value) => SetStyle(name, value.HasValue ? Format(value.Value) + "px" : null);

        protected float? GetLength(string name)
        {
            string? value = GetStyle(name);
            return value != null && value.EndsWith("px", StringComparison.Ordinal)
                && float.TryParse(value.Substring(0, value.Length - 2), NumberStyles.Float, CultureInfo.InvariantCulture, out float length)
                ? length : (float?)null;
        }

        private float GetNumber(string name, float fallback) => float.TryParse(GetStyle(name), NumberStyles.Float,
            CultureInfo.InvariantCulture, out float number) ? number : fallback;
        private void SetNumber(string name, float value) => SetStyle(name, Format(value));

        private static string Format(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }

    public class FlexPanel : UiNode
    {
        private static readonly string[] Directions = { "row", "column", "row-reverse", "column-reverse" };
        private static readonly string[] Alignments = { "stretch", "flex-start", "center", "flex-end", "baseline" };
        private static readonly string[] Justifications = { "flex-start", "center", "flex-end", "space-between", "space-around", "space-evenly" };
        public UiChildren Children { get; }
        internal override IReadOnlyList<UiNode> ChildNodes => Children;

        public FlexPanel() : base("div", "flex") { Children = new UiChildren(this); }

        public FlexDirection Direction
        {
            get => (FlexDirection)Math.Max(0, Array.IndexOf(Directions, GetStyle("flex-direction")));
            set => SetStyle("flex-direction", Directions[(int)value]);
        }
        public FlexAlign AlignItems
        {
            get => (FlexAlign)Math.Max(0, Array.IndexOf(Alignments, GetStyle("align-items")));
            set => SetStyle("align-items", Alignments[(int)value]);
        }
        public FlexJustify JustifyContent
        {
            get => (FlexJustify)Math.Max(0, Array.IndexOf(Justifications, GetStyle("justify-content")));
            set => SetStyle("justify-content", Justifications[(int)value]);
        }
        public float Gap { get => GetLength("gap") ?? 0; set => SetLength("gap", value); }
        public bool Wrap { get => GetStyle("flex-wrap") == "wrap"; set => SetStyle("flex-wrap", value ? "wrap" : "nowrap"); }
    }

    public sealed class UiChildren : IReadOnlyList<UiNode>
    {
        private readonly FlexPanel _parent;
        private readonly List<UiNode> _items = new List<UiNode>();

        internal UiChildren(FlexPanel parent) { _parent = parent; }
        public int Count => _items.Count;
        public UiNode this[int index] => _items[index];
        public IEnumerator<UiNode> GetEnumerator() => _items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public void Add(UiNode node)
        {
            if (node == null) throw new ArgumentNullException(nameof(node));
            if (node.Parent != null || node.Document != null)
                throw new InvalidOperationException("The control already belongs to a UI tree.");
            for (UiNode? ancestor = _parent; ancestor != null; ancestor = ancestor.Parent)
                if (ancestor == node)
                    throw new InvalidOperationException("A control cannot contain itself.");

            _parent.Document?.Attach(node, _parent.NativeId);
            node.Parent = _parent;
            _items.Add(node);
        }

        public bool Remove(UiNode node)
        {
            if (!_items.Contains(node)) return false;
            var document = _parent.Document;
            document?.Remove(node);
            _items.Remove(node);
            node.Parent = null;
            document?.CancelInvalidPointers();
            return true;
        }

        public void Clear()
        {
            while (_items.Count > 0)
                Remove(_items[_items.Count - 1]);
        }
    }

    public partial class ScrollPanel : FlexPanel
    {
        public ScrollPanel()
        {
            Direction = FlexDirection.Column;
            SetStyle("overflow-y", "auto");
            SetStyle("overflow-x", "hidden");
        }
    }

    public class Label : UiNode
    {
        private string _text;
        public Label(string text = "") : this("div", text) { }
        protected Label(string tag, string text) : base(tag) { _text = text ?? ""; }

        public string Text
        {
            get => _text;
            set
            {
                string text = value ?? "";
                if (_text == text) return;
                if (Document != null)
                    UiDocument.Check(UiNative.SetText(Document.Handle, NativeId, text), "set text");
                _text = text;
            }
        }

        internal override void Apply()
        {
            base.Apply();
            UiDocument.Check(UiNative.SetText(Document!.Handle, NativeId, _text), "set text");
        }
    }

    public sealed class Button : Label
    {
        public Button(string text = "", Action? click = null) : base("button", text)
        {
            if (click != null) Click += click;
        }
    }

    public sealed class ImageView : UiNode
    {
        public ImageView(string source) : base("img") { Source = source; }
        /// <summary>Texture path relative to the document's source URL.</summary>
        public string Source { get => GetAttribute("src") ?? ""; set => SetAttribute("src", value); }
    }
}
