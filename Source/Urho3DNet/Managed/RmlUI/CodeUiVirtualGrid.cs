// This work is licensed under the terms of the MIT license.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Urho3DNet.FlexUI
{
    internal struct ScrollMetrics
    {
        public float Top;
        public float Width;
        public float Height;
        public float ContentHeight;
    }

    public partial class ScrollPanel
    {
        private float? _pendingOffset;

        internal ScrollMetrics ReadMetrics()
        {
            ScrollMetrics metrics = default;
            if (Document != null)
                UiDocument.Check(UiNative.GetScrollMetrics(Document.Handle, NativeId, out metrics.Top,
                    out metrics.Width, out metrics.Height, out metrics.ContentHeight), "read scroll metrics");
            return metrics;
        }

        public float ScrollOffset => Document != null ? ReadMetrics().Top : _pendingOffset ?? 0;
        public float ViewportHeight => ReadMetrics().Height;
        public float MaxScrollOffset
        {
            get { var metrics = ReadMetrics(); return Math.Max(0, metrics.ContentHeight - metrics.Height); }
        }

        /// <summary>Scroll in UI canvas pixels. Requests made before layout are applied on the first layout.</summary>
        public void ScrollTo(float offset)
        {
            if (float.IsNaN(offset) || float.IsInfinity(offset)) throw new ArgumentOutOfRangeException(nameof(offset));
            StopInertia();
            ApplyOffset(offset);
        }

        private void ApplyOffset(float offset)
        {
            offset = Math.Max(0, offset);
            _pendingOffset = offset;
            if (Document != null && ReadMetrics().Height > 0)
            {
                UiDocument.Check(UiNative.ScrollTo(Document.Handle, NativeId, offset), "scroll element");
                _pendingOffset = null;
            }
        }

        public void ScrollBy(float delta) => ScrollTo(ScrollOffset + delta);

        internal virtual void OnLayout()
        {
            if (_pendingOffset.HasValue) ApplyOffset(_pendingOffset.Value);
            UpdateInertia();
        }
    }

    /// <summary>Fixed-height rows or grid with bounded realized controls; use Refresh after changing item data.</summary>
    public sealed class VirtualGrid<T> : ScrollPanel
    {
        private readonly IReadOnlyList<T> _items;
        private readonly Func<T, int, UiNode> _create;
        private readonly Action<UiNode, T, int>? _bind;
        private readonly FlexPanel _content = new FlexPanel();
        private readonly Dictionary<int, UiNode> _realized = new Dictionary<int, UiNode>();
        private readonly Stack<UiNode> _pool = new Stack<UiNode>();
        private readonly float _rowHeight;
        private readonly float _gap;
        private readonly int _columns;
        private readonly int _overscanRows;
        private int _lastCount = -1;
        private float _lastWidth = -1;
        private int _lastFirst = -1;
        private int _lastEnd = -1;
        private bool _refreshRequested;

        public VirtualGrid(IReadOnlyList<T> items, Func<T, int, UiNode> create,
            float itemHeight, int columns = 1, float gap = 0, int overscanRows = 1)
            : this(items, create, null, itemHeight, columns, gap, overscanRows)
        {
        }

        /// <summary>Create cells once and bind them to new items as the viewport moves.
        /// Register event handlers in create and update item-specific state in bind.</summary>
        public static VirtualGrid<T> CreateRecycling<TControl>(IReadOnlyList<T> items,
            Func<TControl> create, Action<TControl, T, int> bind,
            float itemHeight, int columns = 1, float gap = 0, int overscanRows = 1)
            where TControl : UiNode
        {
            if (create == null) throw new ArgumentNullException(nameof(create));
            if (bind == null) throw new ArgumentNullException(nameof(bind));
            return new VirtualGrid<T>(items, (_, _) => create(), (node, item, index) => bind((TControl)node, item, index),
                itemHeight, columns, gap, overscanRows);
        }

        private VirtualGrid(IReadOnlyList<T> items, Func<T, int, UiNode> create, Action<UiNode, T, int>? bind,
            float itemHeight, int columns, float gap, int overscanRows)
        {
            _items = items ?? throw new ArgumentNullException(nameof(items));
            _create = create ?? throw new ArgumentNullException(nameof(create));
            _bind = bind;
            if (!(itemHeight > 0) || float.IsInfinity(itemHeight)) throw new ArgumentOutOfRangeException(nameof(itemHeight));
            if (!(gap >= 0) || float.IsInfinity(gap)) throw new ArgumentOutOfRangeException(nameof(gap));
            if (columns < 1) throw new ArgumentOutOfRangeException(nameof(columns));
            if (overscanRows < 0) throw new ArgumentOutOfRangeException(nameof(overscanRows));
            _rowHeight = itemHeight;
            _gap = gap;
            _columns = columns;
            _overscanRows = overscanRows;
            _content.SetStyle("position", "relative");
            _content.SetStyle("width", "100%");
            _content.FlexShrink = 0;
            Children.Add(_content);
            UpdateExtent();
        }

        public int ItemCount => _items.Count;
        public int RealizedCount => _realized.Count;
        public int PooledCount => _pool.Count;
        public int FirstRealizedIndex => _lastFirst < 0 ? 0 : _lastFirst;

        /// <summary>Rebind the visible range on the next layout, including changes to existing items.</summary>
        public void Refresh()
        {
            _refreshRequested = true;
        }

        private int RowCount => _items.Count == 0 ? 0 : (_items.Count - 1) / _columns + 1;
        private double Stride => (double)_rowHeight + _gap;

        private void UpdateExtent()
        {
            int rows = RowCount;
            double height = rows == 0 ? 0 : rows * Stride - _gap;
            if (height > float.MaxValue) throw new InvalidOperationException("Virtual grid exceeds the native layout size.");
            _content.Height = (float)height;
            _lastCount = _items.Count;
        }

        internal override void OnLayout()
        {
            base.OnLayout();
            if (_refreshRequested || _lastCount != _items.Count)
            {
                _refreshRequested = false;
                foreach (int index in new List<int>(_realized.Keys))
                    Retire(index);
                _lastFirst = _lastEnd = -1;
                UpdateExtent();
                TrimPool(_items.Count);
                // The new extent is measured on the next layout pass.
                return;
            }

            var metrics = ReadMetrics();
            if (metrics.Height <= 0 || metrics.Width <= 0) return;
            float width = Math.Max(0, metrics.Width - Padding * 2);
            int rows = RowCount;
            int firstRow = (int)Math.Max(0, Math.Min(rows, Math.Floor(metrics.Top / Stride) - _overscanRows));
            int endRow = (int)Math.Max(firstRow, Math.Min(rows, Math.Ceiling((metrics.Top + metrics.Height) / Stride) + _overscanRows));
            int first = (int)Math.Min(_items.Count, (long)firstRow * _columns);
            int end = (int)Math.Min(_items.Count, (long)endRow * _columns);
            // Reserve at most the largest possible visible range at this viewport size.
            double capacity = (Math.Ceiling(metrics.Height / Stride) + 1 + 2.0 * _overscanRows) * _columns;
            int retainedCount = (int)Math.Min(_items.Count, capacity);
            if (first == _lastFirst && end == _lastEnd && width == _lastWidth)
            {
                TrimPool(retainedCount - _realized.Count);
                return;
            }

            foreach (int index in new List<int>(_realized.Keys))
            {
                if (index >= first && index < end) continue;
                Retire(index);
            }

            float cellWidth = Math.Max(0, (width - (_columns - 1) * _gap) / _columns);
            for (int index = first; index < end; ++index)
            {
                if (!_realized.TryGetValue(index, out UiNode node))
                {
                    node = Realize(index, cellWidth);
                    _realized.Add(index, node);
                }
                else if (width != _lastWidth)
                    Place(node, index, cellWidth);
            }

            _lastFirst = first;
            _lastEnd = end;
            _lastWidth = width;
            TrimPool(retainedCount - _realized.Count);
        }

        private void Retire(int index)
        {
            UiNode node = _realized[index];
            _realized.Remove(index);
            if (_bind == null)
                _content.Children.Remove(node);
            else
            {
                // Cancel capture and hover while handlers still refer to the old item.
                node.SetRecycled(true);
                _pool.Push(node);
            }
        }

        private UiNode Realize(int index, float width)
        {
            if (_pool.Count > 0)
            {
                UiNode reused = _pool.Peek();
                _bind!(reused, _items[index], index);
                Place(reused, index, width);
                reused.SetRecycled(false);
                _pool.Pop();
                return reused;
            }

            UiNode node = _create(_items[index], index) ?? throw new InvalidOperationException("Virtual grid factory returned null.");
            _bind?.Invoke(node, _items[index], index);
            node.SetStyle("position", "absolute");
            node.SetStyle("box-sizing", "border-box");
            node.SetStyle("overflow", "hidden");
            node.Margin = 0;
            Place(node, index, width);
            _content.Children.Add(node);
            return node;
        }

        private void TrimPool(int maximum)
        {
            while (_pool.Count > Math.Max(0, maximum))
            {
                UiNode node = _pool.Pop();
                _content.Children.Remove(node);
                node.SetRecycled(false);
            }
        }

        private void Place(UiNode node, int index, float width)
        {
            node.Width = width;
            node.Height = _rowHeight;
            node.SetStyle("left", ((index % _columns) * (width + _gap)).ToString(CultureInfo.InvariantCulture) + "px");
            node.SetStyle("top", ((index / _columns) * Stride).ToString(CultureInfo.InvariantCulture) + "px");
        }
    }

    internal static partial class UiNative
    {
        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_GetScrollMetrics")]
        internal static extern int GetScrollMetrics(IntPtr owner, [MarshalAs(UnmanagedType.LPUTF8Str)] string id,
            out float top, out float width, out float height, out float contentHeight);

        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_ScrollTo")]
        internal static extern int ScrollTo(IntPtr owner, [MarshalAs(UnmanagedType.LPUTF8Str)] string id, float top);
    }
}
