// This work is licensed under the terms of the MIT license.
#nullable enable
using System;
using System.Diagnostics;

namespace Urho3DNet.FlexUI
{
    public partial class ScrollPanel
    {
        private const double Friction = 6.0;
        private const double MaximumSpeed = 5000;
        private const double MinimumSpeed = 20;
        private const double ReleaseTimeout = 0.12;
        private int? _dragPointer;
        private bool _inertiaEnabled = true;
        private double _velocity;
        private double _motionOffset;
        private double _lastMotionTime;
        private double _lastMotionPixel;
        private bool _hasVelocity;

        internal static double MotionTime => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency;

        public bool InertiaEnabled
        {
            get => _inertiaEnabled;
            set { _inertiaEnabled = value; if (!value) StopInertia(); }
        }

        public bool IsInertialScrolling => _dragPointer == null && Math.Abs(_velocity) >= MinimumSpeed;

        /// <summary>Stop the release animation. Active pointer dragging remains independent.</summary>
        public void StopInertia()
        {
            _velocity = 0;
            _hasVelocity = false;
        }

        internal bool InterruptInertia()
        {
            bool interrupted = IsInertialScrolling;
            if (_dragPointer == null) StopInertia();
            return interrupted;
        }

        internal bool BeginDrag(int pointerId, double pressTime)
        {
            if (_dragPointer.HasValue) return false;
            StopInertia();
            _dragPointer = pointerId;
            _motionOffset = _lastMotionPixel = ScrollOffset;
            _lastMotionTime = pressTime;
            return true;
        }

        internal void DragBy(int pointerId, float delta, double time)
        {
            if (_dragPointer != pointerId || delta == 0) return;
            var metrics = ReadMetrics();
            double previousOffset = _motionOffset;
            if (Math.Abs(metrics.Top - _lastMotionPixel) > 1)
                previousOffset = metrics.Top;
            _motionOffset = ClampOffset(previousOffset + delta, metrics);
            ApplyOffset((float)_motionOffset);
            _lastMotionPixel = Math.Round(_motionOffset);

            double elapsed = time - _lastMotionTime;
            _lastMotionTime = time;
            if (!_inertiaEnabled || elapsed < 0.004 || elapsed > 0.25)
            {
                StopInertia();
                return;
            }
            double speed = (_motionOffset - previousOffset) / elapsed;
            speed = Math.Max(-MaximumSpeed, Math.Min(MaximumSpeed, speed));
            double weight = 1 - Math.Exp(-elapsed / 0.05);
            _velocity = _hasVelocity ? _velocity + (speed - _velocity) * weight : speed;
            _hasVelocity = true;
        }

        internal void EndDrag(int pointerId, bool released, double time)
        {
            if (_dragPointer != pointerId) return;
            _dragPointer = null;
            if (!released || !_inertiaEnabled || time - _lastMotionTime > ReleaseTimeout ||
                Math.Abs(_velocity) < MinimumSpeed)
                StopInertia();
            _lastMotionTime = time;
        }

        internal void ResetScrollMotion()
        {
            _dragPointer = null;
            StopInertia();
        }

        private void UpdateInertia()
        {
            if (!IsInertialScrolling) return;
            for (UiNode? node = this; node != null; node = node.Parent)
                if (!node.Visible || !node.Enabled) { StopInertia(); return; }

            double now = MotionTime;
            double elapsed = now - _lastMotionTime;
            _lastMotionTime = now;
            var metrics = ReadMetrics();
            if (elapsed > 0.25 || Math.Abs(metrics.Top - _lastMotionPixel) > 1 || metrics.Height <= 0)
            {
                StopInertia();
                return;
            }
            if (elapsed <= 0) return;

            // Integrate exponential drag exactly over the elapsed time, preserving subpixel motion.
            double decay = Math.Exp(-Friction * elapsed);
            double requested = _motionOffset + _velocity * (1 - decay) / Friction;
            _motionOffset = ClampOffset(requested, metrics);
            ApplyOffset((float)_motionOffset);
            _lastMotionPixel = Math.Round(_motionOffset);
            _velocity *= decay;
            if (_motionOffset != requested || Math.Abs(_velocity) < MinimumSpeed)
                StopInertia();
        }

        private static double ClampOffset(double offset, ScrollMetrics metrics) =>
            Math.Max(0, Math.Min(Math.Max(0, metrics.ContentHeight - metrics.Height), offset));
    }
}
