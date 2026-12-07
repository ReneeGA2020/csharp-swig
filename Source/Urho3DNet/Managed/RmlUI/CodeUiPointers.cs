// This work is licensed under the terms of the MIT license.
#nullable enable
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Urho3DNet.FlexUI
{
    public enum UiPointerKind { Down, Move, Up, Cancel, Click, LostCapture, Enter, Leave }

    /// <summary>An independent mouse or touch contact. Pointer zero is the mouse.</summary>
    public sealed class UiPointerEvent
    {
        private readonly UiDocument _document;
        internal UiNode Target { get; }
        public UiPointerKind Kind { get; }
        public int PointerId { get; }
        public Vector2 Position { get; }
        public Vector2 LocalPosition { get; }
        public Vector2 Delta { get; }
        public bool IsDown { get; }
        public bool IsTouch => PointerId != 0;

        internal UiPointerEvent(UiDocument document, UiNode target, UiPointerKind kind, int id,
            Vector2 position, Vector2 localPosition, Vector2 delta, bool isDown)
        {
            _document = document;
            Target = target;
            Kind = kind;
            PointerId = id;
            Position = position;
            LocalPosition = localPosition;
            Delta = delta;
            IsDown = isDown;
        }

        public bool HasCapture => _document.HasCapture(this);
        public bool Capture() => _document.Capture(this);
        public bool ReleaseCapture() => _document.ReleaseCapture(this);
    }

    public sealed partial class UiDocument
    {
        private sealed class PointerState
        {
            public int Id;
            public UiNode Pressed = null!;
            public UiNode? Captured;
            public Vector2 Position;
            public Vector2 PressPosition;
            public double PressTime;
            public ScrollPanel? ScrollCandidate;
            public bool ExplicitCapture;
            public bool Scrolling;
            public bool SuppressClick;
        }

        private readonly Dictionary<int, PointerState> _pointers = new Dictionary<int, PointerState>();
        private static readonly UiNative.PointerCallback PointerCallback = DispatchNativePointer;
        private UiPointerEvent? _currentPointerEvent;
        private UiNode? _mouseHover;
        private Vector2 _mousePosition;

        private static int DispatchNativePointer(IntPtr userData, int phase, int id, int x, int y, IntPtr hitId, int routed)
        {
            try
            {
                var document = (UiDocument)GCHandle.FromIntPtr(userData).Target!;
                if (document._disposing) return 0;
                document._nodes.TryGetValue(Marshal.PtrToStringUTF8(hitId) ?? "", out var hit);
                return document.RoutePointer((UiPointerKind)phase, id, new Vector2(x, y), hit, routed != 0) ? 1 : 0;
            }
            catch (Exception error)
            {
                System.Console.Error.WriteLine(error);
                return 1;
            }
        }

        private bool IsInteractive(UiNode? node)
        {
            if (node == null || node.Document != this || (!node.ReceivesPointer && !(node is ScrollPanel)))
                return false;
            for (UiNode? current = node; current != null; current = current.Parent)
                if (!current.Enabled || !current.Visible) return false;
            return true;
        }

        private UiNode? FindTarget(UiNode? node, int pointerId)
        {
            for (UiNode? current = node; current != null; current = current.Parent)
            {
                if (!current.Visible || !current.Enabled) return null;
                if ((current.ReceivesPointer || pointerId != 0 && current is ScrollPanel) && IsInteractive(current)) return current;
            }
            return null;
        }

        private bool RoutePointer(UiPointerKind kind, int id, Vector2 position, UiNode? hit, bool routed)
        {
            var target = FindTarget(hit, id);
            _pointers.TryGetValue(id, out var state);
            if (kind == UiPointerKind.Down)
            {
                if (state != null) Complete(state, UiPointerKind.Cancel, null, state.Position);
                if (target == null || _disposing) return false;
                state = new PointerState { Id = id, Pressed = target, Captured = target, Position = position,
                    PressPosition = position, PressTime = ScrollPanel.MotionTime };
                if (id != 0)
                    for (UiNode? node = target; node != null; node = node.Parent)
                        if (node is ScrollPanel scroll && scroll.MaxScrollOffset > 0)
                        {
                            state.ScrollCandidate = scroll;
                            state.SuppressClick = scroll.InterruptInertia();
                            break;
                        }
                _pointers[id] = state;
                Send(target, kind, id, position, default, true);
                return true;
            }

            if (state != null)
            {
                if (kind == UiPointerKind.Up || kind == UiPointerKind.Cancel)
                {
                    Complete(state, kind, target, kind == UiPointerKind.Cancel ? state.Position : position);
                    return true;
                }

                var delta = position - state.Position;
                state.Position = position;
                if (!state.ExplicitCapture && !state.Scrolling && state.ScrollCandidate is ScrollPanel scrollPanel
                    && IsInteractive(scrollPanel) && Math.Abs(position.Y - state.PressPosition.Y) >= 6)
                {
                    if (!scrollPanel.BeginDrag(id, state.PressTime))
                    {
                        Complete(state, UiPointerKind.Cancel, null, position);
                        return true;
                    }
                    delta = position - state.PressPosition;
                    var previous = state.Captured;
                    var pressed = state.Pressed;
                    state.Scrolling = true;
                    state.Pressed = scrollPanel;
                    state.Captured = scrollPanel;
                    if (pressed != scrollPanel)
                    {
                        Send(pressed, UiPointerKind.Cancel, id, position, delta, false);
                        if (previous != null && previous != scrollPanel)
                            Send(previous, UiPointerKind.LostCapture, id, position, default, false);
                        if (!_pointers.TryGetValue(id, out var current) || current != state) return true;
                        Send(scrollPanel, UiPointerKind.Down, id, position, default, true);
                    }
                }
                if (state.Scrolling && state.Captured is ScrollPanel scroll && IsInteractive(scroll))
                    scroll.DragBy(id, -delta.Y, ScrollPanel.MotionTime);
                var recipient = state.Captured ?? target;
                if (IsInteractive(recipient)) Send(recipient!, kind, id, position, delta, true);
                return true;
            }

            if (id == 0 && kind == UiPointerKind.Move && !routed)
            {
                var delta = position - _mousePosition;
                _mousePosition = position;
                if (_mouseHover != target)
                {
                    var previous = _mouseHover;
                    _mouseHover = target;
                    if (previous != null) Send(previous, UiPointerKind.Leave, id, position, delta, false);
                    if (IsInteractive(target)) Send(target!, UiPointerKind.Enter, id, position, delta, false);
                }
                if (IsInteractive(target)) Send(target!, kind, id, position, delta, false);
            }
            return false;
        }

        private void Complete(PointerState state, UiPointerKind kind, UiNode? target, Vector2 position)
        {
            _pointers.Remove(state.Id);
            if (state.Scrolling && state.Pressed is ScrollPanel scroll)
                scroll.EndDrag(state.Id, kind == UiPointerKind.Up, ScrollPanel.MotionTime);
            var recipient = state.Captured ?? (kind == UiPointerKind.Cancel ? state.Pressed : target);
            var capture = state.Captured;
            var delta = position - state.Position;
            if (recipient != null) Send(recipient, kind, state.Id, position, delta, false);
            if (capture != null) Send(capture, UiPointerKind.LostCapture, state.Id, position, default, false);
            if (!state.Scrolling && !state.SuppressClick && kind == UiPointerKind.Up && target == state.Pressed && IsInteractive(target))
            {
                Send(target!, UiPointerKind.Click, state.Id, position, default, false);
                if (IsInteractive(target)) target!.DispatchClick();
            }
        }

        private void Send(UiNode node, UiPointerKind kind, int id, Vector2 position, Vector2 delta, bool down)
        {
            Vector2 local = position;
            if (node.Document == this && _native != IntPtr.Zero && UiNative.GetOffset(_native, node.NativeId, out var x, out var y) != 0)
                local -= new Vector2(x, y);
            var pointer = new UiPointerEvent(this, node, kind, id, position, local, delta, down);
            var previous = _currentPointerEvent;
            _currentPointerEvent = pointer;
            try { node.DispatchPointer(pointer); }
            catch (Exception error) { System.Console.Error.WriteLine(error); }
            finally { _currentPointerEvent = previous; }
        }

        internal bool HasCapture(UiPointerEvent pointer) => _pointers.TryGetValue(pointer.PointerId, out var state)
            && state.Captured == pointer.Target;

        internal bool Capture(UiPointerEvent pointer)
        {
            if (_currentPointerEvent != pointer || !pointer.IsDown || !IsInteractive(pointer.Target)
                || !_pointers.TryGetValue(pointer.PointerId, out var state)) return false;
            state.ExplicitCapture = true;
            if (state.Captured == pointer.Target) return true;
            var previous = state.Captured;
            state.Captured = pointer.Target;
            if (previous != null) Send(previous, UiPointerKind.LostCapture, state.Id, state.Position, default, true);
            return HasCapture(pointer);
        }

        internal bool ReleaseCapture(UiPointerEvent pointer)
        {
            if (_currentPointerEvent != pointer || !_pointers.TryGetValue(pointer.PointerId, out var state)
                || state.Captured != pointer.Target) return false;
            state.Captured = null;
            state.ExplicitCapture = false;
            if (state.Scrolling && state.Pressed is ScrollPanel scroll)
                scroll.EndDrag(state.Id, false, ScrollPanel.MotionTime);
            Send(pointer.Target, UiPointerKind.LostCapture, state.Id, state.Position, default, true);
            return true;
        }

        internal void CancelInvalidPointers()
        {
            foreach (PointerState state in new List<PointerState>(_pointers.Values))
            {
                if (_pointers.ContainsKey(state.Id) && (!IsInteractive(state.Pressed)
                    || (state.Captured != null && !IsInteractive(state.Captured))))
                    Complete(state, UiPointerKind.Cancel, null, state.Position);
            }
            if (_mouseHover != null && !IsInteractive(_mouseHover))
            {
                UiNode previous = _mouseHover;
                _mouseHover = null;
                Send(previous, UiPointerKind.Leave, 0, _mousePosition, default, false);
            }
        }

        private void CancelAllPointers()
        {
            foreach (PointerState state in new List<PointerState>(_pointers.Values))
                if (_pointers.ContainsKey(state.Id)) Complete(state, UiPointerKind.Cancel, null, state.Position);
            if (_mouseHover != null)
            {
                UiNode previous = _mouseHover;
                _mouseHover = null;
                Send(previous, UiPointerKind.Leave, 0, _mousePosition, default, false);
            }
        }
    }

    internal static partial class UiNative
    {
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate int PointerCallback(IntPtr userData, int phase, int id, int x, int y, IntPtr hitId, int routed);

        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_GetOffset")]
        internal static extern int GetOffset(IntPtr owner, [MarshalAs(UnmanagedType.LPUTF8Str)] string id, out float x, out float y);
    }
}
