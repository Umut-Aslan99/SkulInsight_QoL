using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace DamageInsight.Crash;

/// <summary>
/// Where the game's main thread stands during a freeze (SPECS_NEXT A3, COOP_LOG 80 i; Umut's crash U2 = F2: the game
/// froze 2 s after a down and the report could only say "none of SkulInsight's code was running").
/// <para>
/// Safety first, because this pauses the game's thread: while it is paused, this only copies its registers and the top
/// of its stack (at most 64 KB) into buffers made beforehand, and resumes it at once. Nothing in that window calls Mono
/// or walks frames (either could wait for a lock the frozen thread holds, and the game would never come back). The
/// copy is read afterwards: every 8-byte value on it that points into code is a return address of a caller, most
/// likely: Mono-compiled methods (the game's, the mods', Harmony's patches) get their names from Mono, native code its
/// DLL and offset (UnityPlayer.dll offsets can be named later with Unity's symbol server). A stack scan, not an unwind:
/// the chain is right in the order found, with now and then a stale value from an older call. 64-bit Windows only.
/// The whole read runs on its own thread and is given up after a timeout (then no more tries this session).
/// </para>
/// </summary>
// REVIEW(fable): A3. Suspends the game's main thread from another thread for microseconds (pre-warmed P/Invokes only),
// then names values of the stack copy with mono_jit_info_table_find / mono_method_full_name and module ranges.
internal static class MainThreadStack
{
    private const uint ThreadSuspendResume = 0x0002, ThreadGetContext = 0x0008, ThreadQueryInformation = 0x0040;
    private const uint ContextAmd64 = 0x00100000, ContextFull = ContextAmd64 | 0x1 | 0x2; // control + integer
    private const int ContextSize = 1232, ContextFlagsOffset = 0x30, RspOffset = 0x98, RipOffset = 0xF8;
    private const int StackCopyBytes = 64 * 1024;
    private const int MaxLines = 40;
    private const uint FromAddress = 0x4, UnchangedRefcount = 0x2;
    private const uint ImageScnMemExecute = 0x20000000;

    private static IntPtr _thread;
    private static uint _threadId;
    private static volatile bool _broken;
    private static IntPtr _context; // 16-byte aligned CONTEXT, made once
    private static IntPtr _contextBlock;
    private static readonly byte[] Stack = new byte[StackCopyBytes];
    private static readonly MemoryBasicInformation[] Query = new MemoryBasicInformation[1];
    private static UIntPtr _querySize;

    /// <summary>On the main thread, once at the start: opens the thread and warms every call used while it is paused.</summary>
    public static void Init()
    {
        if (IntPtr.Size != 8 || Environment.OSVersion.Platform != PlatformID.Win32NT || _thread != IntPtr.Zero)
            return;
        try
        {
            _threadId = GetCurrentThreadId();
            _thread = OpenThread(ThreadSuspendResume | ThreadGetContext | ThreadQueryInformation, false, _threadId);
            if (_thread == IntPtr.Zero)
                return;
            _contextBlock = Marshal.AllocHGlobal(ContextSize + 16);
            _context = new IntPtr((_contextBlock.ToInt64() + 15) & ~15L);
            // Every call of the paused window once now, so none of them is compiled (Mono's locks) while it is paused.
            _querySize = (UIntPtr)(uint)Marshal.SizeOf(typeof(MemoryBasicInformation));
            Marshal.WriteInt32(_context, ContextFlagsOffset, unchecked((int)ContextFull));
            GetThreadContext(IntPtr.Zero, _context);
            SuspendThread(IntPtr.Zero);
            ResumeThread(IntPtr.Zero);
            VirtualQuery(_context, Query, _querySize);
            Marshal.Copy(_context, Stack, 0, 16);
            Marshal.ReadInt64(_context, RspOffset);
            long warm = Math.Min(Query[0].BaseAddress.ToInt64() + (long)Query[0].RegionSize.ToUInt64(), 1L);
            if (warm == long.MinValue)
                Plugin.Log?.LogInfo("[Freeze] -"); // keeps the warm-up from being dropped
        }
        catch (Exception e)
        {
            _thread = IntPtr.Zero;
            Plugin.Log?.LogWarning("[Freeze] the main thread's stack can't be read in a freeze: " + e.Message);
        }
    }

    /// <summary>The freeze watch: the main thread's stack as lines (innermost first), "" when off or not possible.</summary>
    public static string Capture(int timeoutMs)
    {
        if (_thread == IntPtr.Zero || _broken || GetCurrentThreadId() == _threadId)
            return "";
        string result = null;
        var worker = new Thread(() =>
        {
            try
            {
                result = CaptureNow();
            }
            catch (Exception e)
            {
                result = "(the stack could not be read: " + e.GetType().Name + ")";
            }
        }) { IsBackground = true, Name = "SkulInsight freeze stack" };
        worker.Start();
        if (worker.Join(timeoutMs))
            return result ?? "";
        _broken = true; // it may wait for a lock of the frozen game: never again this session
        return "(reading the stack took too long; not tried again this session)";
    }

    private static string CaptureNow()
    {
        // ---- the paused window: copies only ----
        long rip, rsp;
        int copied;
        if (SuspendThread(_thread) == uint.MaxValue)
            return "(the main thread could not be paused)";
        try
        {
            Marshal.WriteInt32(_context, ContextFlagsOffset, unchecked((int)ContextFull));
            if (!GetThreadContext(_thread, _context))
                return "(the main thread's registers could not be read)";
            rip = Marshal.ReadInt64(_context, RipOffset);
            rsp = Marshal.ReadInt64(_context, RspOffset);
            copied = 0;
            if (VirtualQuery(new IntPtr(rsp), Query, _querySize) != UIntPtr.Zero)
            {
                long end = Query[0].BaseAddress.ToInt64() + (long)Query[0].RegionSize.ToUInt64();
                long length = Math.Min(StackCopyBytes, end - rsp);
                if (length > 0 && Query[0].State == 0x1000) // MEM_COMMIT
                {
                    Marshal.Copy(new IntPtr(rsp), Stack, 0, (int)length);
                    copied = (int)length;
                }
            }
        }
        finally
        {
            ResumeThread(_thread);
        }
        // ---- the game runs again: name what was copied ----
        var names = new Namer();
        var lines = new List<string> { "at " + names.Of(rip) };
        string last = lines[0];
        for (int i = 0; i + 8 <= copied && lines.Count < MaxLines; i += 8)
        {
            long value = BitConverter.ToInt64(Stack, i);
            string name = names.CodeOrNull(value);
            if (name == null)
                continue;
            string line = "   " + name;
            if (line == last)
                continue; // a recursion or a value kept twice
            last = line;
            lines.Add(line);
        }
        if (lines.Count >= MaxLines)
            lines.Add(FormattableString.Invariant($"   ... ({copied / 1024} KB of stack read)"));
        return string.Join("\n", lines.ToArray());
    }

    /// <summary>Names code addresses: Mono's methods, else a DLL's executable sections.</summary>
    private sealed class Namer
    {
        private readonly IntPtr _domain;
        private readonly Dictionary<long, (string name, List<(long from, long to)> code)> _modules = new();

        public Namer()
        {
            try
            {
                _domain = mono_domain_get();
            }
            catch (Exception)
            {
                _domain = IntPtr.Zero;
            }
        }

        /// <summary>The top frame: named whatever it is.</summary>
        public string Of(long address) =>
            CodeOrNull(address) ?? "0x" + address.ToString("x", CultureInfo.InvariantCulture);

        public string CodeOrNull(long address)
        {
            if (address < 0x10000)
                return null;
            if (_domain != IntPtr.Zero)
            {
                IntPtr info = mono_jit_info_table_find(_domain, new IntPtr(address));
                if (info != IntPtr.Zero)
                {
                    IntPtr method = mono_jit_info_get_method(info);
                    if (method == IntPtr.Zero)
                        return "(Mono code)";
                    IntPtr text = mono_method_full_name(method, 0);
                    if (text == IntPtr.Zero)
                        return "(a Mono method)";
                    try
                    {
                        return PtrToUtf8(text);
                    }
                    finally
                    {
                        mono_free(text);
                    }
                }
            }
            if (!GetModuleHandleExW(FromAddress | UnchangedRefcount, new IntPtr(address), out IntPtr module) || module == IntPtr.Zero)
                return null;
            var known = Module(module.ToInt64());
            foreach (var (from, to) in known.code)
                if (address >= from && address < to)
                    return known.name + "+0x" + (address - module.ToInt64()).ToString("x", CultureInfo.InvariantCulture);
            return null; // the module's data, not its code
        }

        private (string name, List<(long from, long to)> code) Module(long baseAddress)
        {
            if (_modules.TryGetValue(baseAddress, out var known))
                return known;
            var file = new StringBuilder(520);
            GetModuleFileNameW(new IntPtr(baseAddress), file, (uint)file.Capacity);
            string name = System.IO.Path.GetFileName(file.ToString());
            var code = new List<(long, long)>();
            try
            {
                // the PE headers of a loaded module: its sections, the executable ones are its code
                var b = new IntPtr(baseAddress);
                int pe = Marshal.ReadInt32(b, 0x3C);
                int sections = Marshal.ReadInt16(b, pe + 6);
                int optionalSize = Marshal.ReadInt16(b, pe + 20);
                int table = pe + 24 + optionalSize;
                for (int s = 0; s < sections && s < 96; s++)
                {
                    int at = table + 40 * s;
                    uint size = (uint)Marshal.ReadInt32(b, at + 8);
                    uint rva = (uint)Marshal.ReadInt32(b, at + 12);
                    uint flags = (uint)Marshal.ReadInt32(b, at + 36);
                    if ((flags & ImageScnMemExecute) != 0)
                        code.Add((baseAddress + rva, baseAddress + rva + size));
                }
            }
            catch (Exception)
            {
                code.Clear();
            }
            known = (name.Length > 0 ? name : "?", code);
            _modules[baseAddress] = known;
            return known;
        }
    }

    private static string PtrToUtf8(IntPtr text)
    {
        int length = 0;
        while (length < 4096 && Marshal.ReadByte(text, length) != 0)
            length++;
        var bytes = new byte[length];
        Marshal.Copy(text, bytes, 0, length);
        return Encoding.UTF8.GetString(bytes);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryBasicInformation
    {
        public IntPtr BaseAddress;
        public IntPtr AllocationBase;
        public uint AllocationProtect;
        public uint PartitionId; // padding on x64
        public UIntPtr RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
        public uint Padding;
    }

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenThread(uint access, bool inherit, uint threadId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint SuspendThread(IntPtr thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetThreadContext(IntPtr thread, IntPtr context);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern UIntPtr VirtualQuery(IntPtr address, [Out] MemoryBasicInformation[] buffer, UIntPtr length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool GetModuleHandleExW(uint flags, IntPtr address, out IntPtr module);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetModuleFileNameW(IntPtr module, StringBuilder name, uint size);

    [DllImport("mono-2.0-bdwgc.dll")]
    private static extern IntPtr mono_domain_get();

    [DllImport("mono-2.0-bdwgc.dll")]
    private static extern IntPtr mono_jit_info_table_find(IntPtr domain, IntPtr address);

    [DllImport("mono-2.0-bdwgc.dll")]
    private static extern IntPtr mono_jit_info_get_method(IntPtr info);

    [DllImport("mono-2.0-bdwgc.dll")]
    private static extern IntPtr mono_method_full_name(IntPtr method, int signature);

    [DllImport("mono-2.0-bdwgc.dll")]
    private static extern void mono_free(IntPtr pointer);
}
