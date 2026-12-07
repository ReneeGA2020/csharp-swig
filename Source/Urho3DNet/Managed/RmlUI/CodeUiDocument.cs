// This work is licensed under the terms of the MIT license.
#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;

namespace Urho3DNet
{
    public partial class RmlUI
    {
        /// <summary>Create a native UI document from a C# control tree. Dispose it before shutting down the engine.</summary>
        public FlexUI.UiDocument CreateDocument(FlexUI.UiNode root, string styleSheet = "", string sourceUrl = "UI/__code__.rml")
        {
            return new FlexUI.UiDocument(this, root, styleSheet, sourceUrl);
        }
    }
}

namespace Urho3DNet.FlexUI
{
    /// <summary>A retained RmlUi document. All operations must run on the engine's UI thread.</summary>
    public sealed partial class UiDocument : IDisposable
    {
        private static readonly UiNative.ClickCallback ClickCallback = DispatchClick;
        private static readonly UiNative.LayoutCallback LayoutCallback = DispatchLayout;
        private readonly Dictionary<string, UiNode> _nodes = new Dictionary<string, UiNode>();
        private readonly List<ScrollPanel> _scrollPanels = new List<ScrollPanel>();
        private readonly int _uiThread = Environment.CurrentManagedThreadId;
        private GCHandle _callbackHandle;
        private IntPtr _native;
        private int _nextId;
        private bool _disposing;
        private bool _visible;

        public UiNode Root { get; }

        internal UiDocument(RmlUI ui, UiNode root, string styleSheet, string sourceUrl)
        {
            Root = root ?? throw new ArgumentNullException(nameof(root));
            if (root.Parent != null || root.Document != null)
                throw new InvalidOperationException("The root already belongs to a UI tree.");

            _callbackHandle = GCHandle.Alloc(this);
            try
            {
                string markup = "<rml><head><style>body { font-family: \"Noto Sans\"; color: white; }\n"
                    + "scrollbarvertical { width: 12dp; background-color: #00000030; }\n"
                    + "scrollbarvertical sliderarrowinc, scrollbarvertical sliderarrowdec { height: 0dp; }\n"
                    + "scrollbarvertical sliderbar { width: 12dp; background-color: #ffffff93; }\n"
                    + styleSheet + "</style></head><body></body></rml>";
                _native = UiNative.Create(RmlUI.getCPtr(ui), markup, sourceUrl, ClickCallback, PointerCallback, LayoutCallback,
                    GCHandle.ToIntPtr(_callbackHandle));
                if (_native == IntPtr.Zero)
                    throw new InvalidOperationException("RmlUi could not create the document.");
                Attach(root, "");
                Show();
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Show()
        {
            Check(UiNative.Show(Handle, 1), "show document");
            _visible = true;
        }
        public void Hide()
        {
            Check(UiNative.Show(Handle, 0), "hide document");
            _visible = false;
            CancelAllPointers();
            foreach (var panel in _scrollPanels)
                panel.ResetScrollMotion();
        }

        internal IntPtr Handle
        {
            get
            {
                VerifyThread();
                if (_native == IntPtr.Zero)
                    throw new ObjectDisposedException(nameof(UiDocument));
                return _native;
            }
        }

        private void VerifyThread()
        {
            if (Environment.CurrentManagedThreadId != _uiThread)
                throw new InvalidOperationException("UI operations must run on the engine's UI thread.");
        }

        internal static void Check(int result, string operation)
        {
            if (result == 0)
                throw new InvalidOperationException("RmlUi could not " + operation + ".");
        }

        internal void Attach(UiNode node, string parentId)
        {
            string id = "ui-" + (++_nextId).ToString(CultureInfo.InvariantCulture);
            Check(UiNative.Append(Handle, parentId, id, node.Tag), "create " + node.Tag);
            node.Document = this;
            node.NativeId = id;
            _nodes.Add(id, node);
            try
            {
                node.Apply();
                foreach (UiNode child in node.ChildNodes)
                    Attach(child, id);
                if (node is ScrollPanel scrollPanel)
                    _scrollPanels.Add(scrollPanel);
            }
            catch
            {
                UiNative.Remove(Handle, id);
                Detach(node);
                throw;
            }
        }

        internal void Remove(UiNode node)
        {
            Check(UiNative.Remove(Handle, node.NativeId), "remove element");
            Detach(node);
        }

        private void Detach(UiNode node)
        {
            foreach (UiNode child in node.ChildNodes)
                Detach(child);
            _nodes.Remove(node.NativeId);
            if (node is ScrollPanel scrollPanel)
            {
                scrollPanel.ResetScrollMotion();
                _scrollPanels.Remove(scrollPanel);
            }
            node.Document = null;
            node.NativeId = "";
            node.ResetPointerStyle();
        }

        private static int DispatchClick(IntPtr userData, IntPtr idAddress)
        {
            try
            {
                var document = (UiDocument)GCHandle.FromIntPtr(userData).Target!;
                string? id = Marshal.PtrToStringUTF8(idAddress);
                return id != null && document._nodes.TryGetValue(id, out var node) && node.DispatchClick() ? 1 : 0;
            }
            catch (Exception error)
            {
                // Never unwind a managed exception through a native event dispatcher.
                System.Console.Error.WriteLine(error);
                return 1;
            }
        }

        private static void DispatchLayout(IntPtr userData)
        {
            try
            {
                var document = (UiDocument)GCHandle.FromIntPtr(userData).Target!;
                if (document._disposing || !document._visible) return;
                // Layout callbacks may realize or remove other scroll panels.
                foreach (var panel in document._scrollPanels.ToArray())
                    if (panel.Document == document) panel.OnLayout();
            }
            catch (Exception error) { System.Console.Error.WriteLine(error); }
        }

        public void Dispose()
        {
            VerifyThread();
            if (_disposing) return;
            _disposing = true;
            CancelAllPointers();
            if (_native != IntPtr.Zero)
            {
                UiNative.Destroy(_native);
                _native = IntPtr.Zero;
                Detach(Root);
            }
            if (_callbackHandle.IsAllocated)
                _callbackHandle.Free();
        }
    }

    internal static partial class UiNative
    {
        private const string Library = Urho3DPINVOKE.DllImportModule;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate int ClickCallback(IntPtr userData, IntPtr id);
        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        internal delegate void LayoutCallback(IntPtr userData);

        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_Create")]
        internal static extern IntPtr Create(HandleRef ui, [MarshalAs(UnmanagedType.LPUTF8Str)] string markup,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string sourceUrl, ClickCallback callback, PointerCallback pointerCallback,
            LayoutCallback layoutCallback, IntPtr userData);

        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_Destroy")]
        internal static extern void Destroy(IntPtr owner);

        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_Show")]
        internal static extern int Show(IntPtr owner, int visible);

        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_Append")]
        internal static extern int Append(IntPtr owner, [MarshalAs(UnmanagedType.LPUTF8Str)] string parentId,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string id, [MarshalAs(UnmanagedType.LPUTF8Str)] string tag);

        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_Remove")]
        internal static extern int Remove(IntPtr owner, [MarshalAs(UnmanagedType.LPUTF8Str)] string id);

        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_SetProperty")]
        internal static extern int SetProperty(IntPtr owner, [MarshalAs(UnmanagedType.LPUTF8Str)] string id,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string? value);

        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_SetAttribute")]
        internal static extern int SetAttribute(IntPtr owner, [MarshalAs(UnmanagedType.LPUTF8Str)] string id,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string name, [MarshalAs(UnmanagedType.LPUTF8Str)] string? value);

        [DllImport(Library, EntryPoint = "Urho3D_RmlCodeDocument_SetText")]
        internal static extern int SetText(IntPtr owner, [MarshalAs(UnmanagedType.LPUTF8Str)] string id,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string text);
    }
}
