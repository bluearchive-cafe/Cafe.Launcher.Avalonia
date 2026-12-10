using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Cafe.Launcher.UI.Controls.VideoBackground;

/// <summary>libmpv C ABI 与参数内存所有者；运行库由显式绝对路径加载，不改变进程搜索路径。</summary>
internal sealed class MpvNative : IDisposable
{
    private const int MpvFormatInt64 = 4;
    private const int MpvFormatNodeMap = 8;
    private const int MpvFormatByteArray = 9;

    private readonly SafeNativeLibraryHandle library;
    private readonly List<SafeNativeLibraryHandle> dependencies = [];
    private readonly List<SafeUnmanagedMemoryHandle> allocations = [];
    private static int activeLibraryCount;
    private bool disposed;
    private nint screenshotArguments;

    internal sealed class SafeNativeLibraryHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        private readonly bool trackActiveCount;

        internal SafeNativeLibraryHandle(nint handle, bool trackActiveCount = false)
            : base(ownsHandle: true)
        {
            SetHandle(handle);
            this.trackActiveCount = trackActiveCount;
            if (trackActiveCount && !IsInvalid)
            {
                Interlocked.Increment(ref activeLibraryCount);
            }
        }

        protected override bool ReleaseHandle()
        {
            NativeLibrary.Free(handle);
            if (trackActiveCount)
            {
                Interlocked.Decrement(ref activeLibraryCount);
            }

            return true;
        }
    }

    internal sealed class SafeUnmanagedMemoryHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        internal SafeUnmanagedMemoryHandle(nint handle) : base(ownsHandle: true)
        {
            SetHandle(handle);
        }

        protected override bool ReleaseHandle()
        {
            Marshal.FreeHGlobal(handle);
            return true;
        }
    }

    internal int AllocationCount => allocations.Count;
    internal static int ActiveLibraryCount => Volatile.Read(ref activeLibraryCount);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate nint Create();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int Initialize(nint handle);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int SetString(nint handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string name,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string value);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int Command(nint handle, nint arguments);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int CommandResult(nint handle, nint arguments, out Node result);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void ReleaseNode(ref Node node);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate nint GetString(nint handle, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void Release(nint handle);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int CreateRender(out nint context, nint handle, nint parameters);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate int Render(nint context, nint parameters);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void UpdateCallback(nint context);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void SetUpdate(nint context, nint callback, nint callbackContext);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate nint GetProc(nint context, [MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate nint Wait(nint handle, double timeout);

    [StructLayout(LayoutKind.Sequential)]
    internal struct PlayerEvent
    {
        internal int Id;
        internal int Error;
        internal ulong ReplyUserData;
        internal nint Data;
    }

    // mpv_node's union occupies eight bytes on the supported 64-bit runtimes.
    [StructLayout(LayoutKind.Explicit)]
    internal struct Node
    {
        [FieldOffset(0)] internal nint Pointer;
        [FieldOffset(0)] internal long Integer;
        [FieldOffset(8)] internal int Format;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NodeList
    {
        internal int Count;
        internal nint Values;
        internal nint Keys;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ByteArray
    {
        internal nint Data;
        internal nuint Size;
    }

    /// <summary>A copied screenshot with tightly packed BGRX rows; no native allocation escapes its owner.</summary>
    internal sealed record VideoFrame(int Width, int Height, byte[] Pixels);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Parameter(int type, nint data)
    {
        internal int Type = type;
        internal nint Data = data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct GlInit(nint callback)
    {
        internal nint Callback = callback;
        internal nint Context = 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Framebuffer(int framebuffer, int width, int height)
    {
        internal int FramebufferId = framebuffer;
        internal int Width = width;
        internal int Height = height;
        internal int InternalFormat = 0;
    }

    internal readonly Create NewPlayer;
    internal readonly Initialize InitializePlayer;
    internal readonly SetString SetOption;
    internal readonly SetString SetProperty;
    internal readonly Command SendCommand;
    private readonly CommandResult sendCommandResult;
    private readonly ReleaseNode freeNode;
    internal readonly GetString GetProperty;
    internal readonly Release Free;
    internal readonly Release DestroyPlayer;
    internal readonly CreateRender NewRender;
    internal readonly Render Draw;
    internal readonly Release DestroyRender;
    internal readonly SetUpdate SetUpdateCallback;
    internal readonly Wait WaitEvent;

    internal MpvNative(string path)
    {
        try
        {
            // Prefer fixed system locations. Portable builds carry fallbacks for
            // missing libraries; bare names would also search untrusted paths.
            if (OperatingSystem.IsLinux() && Path.IsPathFullyQualified(path) &&
                File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "libva.so.2")))
            {
                var directory = Path.GetDirectoryName(path)!;
                foreach (var name in new[] { "libasound.so.2", "libva.so.2", "libva-drm.so.2" })
                {
                    var loaded = false;
                    foreach (var candidate in VideoBackgroundRuntime.GetLinuxSystemLibraryPaths(RuntimeInformation.ProcessArchitecture, name))
                    {
                        if (!File.Exists(candidate) || !NativeLibrary.TryLoad(candidate, out var dependency)) continue;
                        dependencies.Add(new SafeNativeLibraryHandle(dependency));
                        loaded = true;
                        break;
                    }
                    if (loaded) continue;
                    var fallback = Path.Combine(directory, name);
                    if (File.Exists(fallback) && NativeLibrary.TryLoad(fallback, out var bundled))
                        dependencies.Add(new SafeNativeLibraryHandle(bundled));
                }
            }
            library = new SafeNativeLibraryHandle(NativeLibrary.Load(path), trackActiveCount: true);
        }
        catch
        {
            ReleaseDependencies();
            throw;
        }
        try
        {
            NewPlayer = Export<Create>("mpv_create");
            InitializePlayer = Export<Initialize>("mpv_initialize");
            SetOption = Export<SetString>("mpv_set_option_string");
            SetProperty = Export<SetString>("mpv_set_property_string");
            SendCommand = Export<Command>("mpv_command");
            sendCommandResult = Export<CommandResult>("mpv_command_ret");
            freeNode = Export<ReleaseNode>("mpv_free_node_contents");
            GetProperty = Export<GetString>("mpv_get_property_string");
            Free = Export<Release>("mpv_free");
            DestroyPlayer = Export<Release>("mpv_terminate_destroy");
            NewRender = Export<CreateRender>("mpv_render_context_create");
            Draw = Export<Render>("mpv_render_context_render");
            DestroyRender = Export<Release>("mpv_render_context_free");
            SetUpdateCallback = Export<SetUpdate>("mpv_render_context_set_update_callback");
            WaitEvent = Export<Wait>("mpv_wait_event");
        }
        catch
        {
            library.Dispose();
            ReleaseDependencies();
            throw;
        }
    }

    private T Export<T>(string name) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(
            NativeLibrary.GetExport(library.DangerousGetHandle(), name));

    internal nint Allocate<T>(T value) where T : struct
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var allocation = new SafeUnmanagedMemoryHandle(Marshal.AllocHGlobal(Marshal.SizeOf<T>()));
        allocations.Add(allocation);
        var pointer = allocation.DangerousGetHandle();
        Marshal.StructureToPtr(value, pointer, false);
        return pointer;
    }

    internal nint String(string text)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var bytes = System.Text.Encoding.UTF8.GetBytes(text + '\0');
        var allocation = new SafeUnmanagedMemoryHandle(Marshal.AllocHGlobal(bytes.Length));
        allocations.Add(allocation);
        var pointer = allocation.DangerousGetHandle();
        Marshal.Copy(bytes, 0, pointer, bytes.Length);
        return pointer;
    }

    internal nint Parameters(params Parameter[] values)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var size = Marshal.SizeOf<Parameter>();
        var allocation = new SafeUnmanagedMemoryHandle(Marshal.AllocHGlobal(size * (values.Length + 1)));
        allocations.Add(allocation);
        var pointer = allocation.DangerousGetHandle();
        for (var i = 0; i <= values.Length; i++)
        {
            Marshal.StructureToPtr(i == values.Length ? default : values[i], pointer + i * size, false);
        }
        return pointer;
    }

    internal void Load(nint player, string path)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        // libmpv interprets URI-looking relative names as protocols before
        // FFmpeg's nested-protocol restrictions apply. Always pass a file path.
        var absolutePath = Path.GetFullPath(path);
        using var arguments = new SafeUnmanagedMemoryHandle(Marshal.AllocHGlobal(IntPtr.Size * 3));
        var argumentsPointer = arguments.DangerousGetHandle();
        var command = Marshal.StringToCoTaskMemUTF8("loadfile");
        var file = Marshal.StringToCoTaskMemUTF8(absolutePath);
        try
        {
            Marshal.WriteIntPtr(argumentsPointer, command);
            Marshal.WriteIntPtr(argumentsPointer, IntPtr.Size, file);
            Marshal.WriteIntPtr(argumentsPointer, IntPtr.Size * 2, 0);
            Check(SendCommand(player, argumentsPointer), "loadfile");
        }
        finally
        {
            Marshal.FreeCoTaskMem(command);
            Marshal.FreeCoTaskMem(file);
        }
    }

    internal string Read(nint player, string name)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        var pointer = GetProperty(player, name);
        if (pointer == 0) return "unavailable";
        try { return Marshal.PtrToStringUTF8(pointer) ?? "unavailable"; }
        finally { Free(pointer); }
    }

    /// <summary>Copies the paused video's frame via screenshot-raw; unavailable frames return null.</summary>
    internal VideoFrame? CaptureVideoFrame(nint player)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (screenshotArguments == 0)
        {
            var allocation = new SafeUnmanagedMemoryHandle(Marshal.AllocHGlobal(IntPtr.Size * 3));
            allocations.Add(allocation);
            screenshotArguments = allocation.DangerousGetHandle();
            Marshal.WriteIntPtr(screenshotArguments, String("screenshot-raw"));
            Marshal.WriteIntPtr(screenshotArguments, IntPtr.Size, String("video"));
            // bgr0 is the default on both older and current mpv; 0.37 does not
            // accept the optional format argument introduced in later versions.
            Marshal.WriteIntPtr(screenshotArguments, IntPtr.Size * 2, 0);
        }

        if (sendCommandResult(player, screenshotArguments, out var result) < 0)
            return null;

        try
        {
            // screenshot-raw returns a node map (MPV_FORMAT_NODE_MAP = 8);
            // its pixels remain valid only until free_node_contents.
            // https://mpv.io/manual/master/#command-screenshot-raw
            if (result.Format != MpvFormatNodeMap || result.Pointer == 0)
            {
                return null;
            }

            var list = Marshal.PtrToStructure<NodeList>(result.Pointer);
            if (list.Count < 0 || list.Keys == 0 || list.Values == 0)
            {
                return null;
            }

            var fields = new Dictionary<string, Node>(list.Count, StringComparer.Ordinal);
            var nodeSize = Marshal.SizeOf<Node>();
            for (var index = 0; index < list.Count; index++)
            {
                var keyPointer = Marshal.ReadIntPtr(list.Keys, index * IntPtr.Size);
                if (keyPointer == 0)
                {
                    continue;
                }

                var key = Marshal.PtrToStringUTF8(keyPointer);
                if (key is not null)
                {
                    fields[key] = Marshal.PtrToStructure<Node>(list.Values + index * nodeSize);
                }
            }

            if (!fields.TryGetValue("w", out var widthNode) || widthNode.Format != MpvFormatInt64
                || !fields.TryGetValue("h", out var heightNode) || heightNode.Format != MpvFormatInt64
                || !fields.TryGetValue("stride", out var strideNode) || strideNode.Format != MpvFormatInt64
                || !fields.TryGetValue("data", out var dataNode) || dataNode.Format != MpvFormatByteArray
                || dataNode.Pointer == 0)
            {
                return null;
            }

            if (widthNode.Integer <= 0 || widthNode.Integer > int.MaxValue / 4
                || heightNode.Integer <= 0 || heightNode.Integer > int.MaxValue)
            {
                return null;
            }

            var width = (int)widthNode.Integer;
            var height = (int)heightNode.Integer;
            var rowBytes = (long)width * 4;
            var totalBytes = rowBytes * height;
            if (totalBytes > int.MaxValue)
            {
                return null;
            }

            var stride = strideNode.Integer;
            // Reject negative or undersized strides so row copies never underflow or overread native memory.
            if (stride < rowBytes || stride > int.MaxValue)
            {
                return null;
            }

            var bytes = Marshal.PtrToStructure<ByteArray>(dataNode.Pointer);
            if (bytes.Data == 0)
            {
                return null;
            }

            var requiredBytes = (ulong)(height - 1) * (ulong)stride + (ulong)rowBytes;
            if (bytes.Size < requiredBytes)
            {
                return null;
            }

            var rowBytesInt = (int)rowBytes;
            var pixels = new byte[(int)totalBytes];
            // Native screenshots can include row padding. Copy rows before releasing the node.
            for (var row = 0; row < height; row++)
            {
                Marshal.Copy(bytes.Data + (nint)((long)row * stride), pixels, row * rowBytesInt, rowBytesInt);
            }

            return new VideoFrame(width, height, pixels);
        }
        finally
        {
            freeNode(ref result);
        }
    }

    internal static void Check(int result, string operation)
    {
        if (result < 0) throw new InvalidOperationException($"libmpv {operation}: {result}");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var allocation in allocations) allocation.Dispose();
        allocations.Clear();
        screenshotArguments = 0;
        library.Dispose();
        ReleaseDependencies();
    }

    private void ReleaseDependencies()
    {
        for (var index = dependencies.Count - 1; index >= 0; index--)
            dependencies[index].Dispose();
        dependencies.Clear();
    }
}
