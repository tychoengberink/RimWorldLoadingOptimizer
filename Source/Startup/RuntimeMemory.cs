#if RW17
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace RimWorldLoadingOptimizer
{
    internal static class RuntimeMemory
    {
        public static nint Table()
        {
            var name = OperatingSystem.IsWindows() ? "coreclr.dll" : OperatingSystem.IsMacOS() ? "libcoreclr.dylib" : "libcoreclr.so";
            return NativeLibrary.TryLoad(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), name), out var runtime) && NativeLibrary.TryGetExport(runtime, "g_dacTable", out var table) ? table : 0;
        }

        public static bool TryRead(nint address, byte[] into)
        {
            var pinned = GCHandle.Alloc(into, GCHandleType.Pinned);
            try
            {
                var buffer = pinned.AddrOfPinnedObject();
                if (OperatingSystem.IsWindows())
                {
                    return ReadProcessMemory(-1, address, buffer, into.Length, out var read) && read == into.Length;
                }
                if (OperatingSystem.IsMacOS())
                {
                    return mach_vm_read_overwrite(task_self_trap(), address, into.Length, buffer, out var read) == 0 && read == into.Length;
                }
                var local = new Block { Address = buffer, Length = into.Length };
                var remote = new Block { Address = address, Length = into.Length };
                return process_vm_readv(Environment.ProcessId, ref local, 1, ref remote, 1, 0) == into.Length;
            }
            finally
            {
                pinned.Free();
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Block
        {
            public nint Address;
            public nint Length;
        }

        [DllImport("kernel32.dll")]
        private static extern bool ReadProcessMemory(nint process, nint address, nint buffer, nint size, out nint read);

        [DllImport("libSystem.dylib")]
        private static extern uint task_self_trap();

        [DllImport("libSystem.dylib")]
        private static extern int mach_vm_read_overwrite(uint task, long address, long size, long buffer, out long read);

        [DllImport("libc")]
        private static extern nint process_vm_readv(int process, ref Block local, nuint localCount, ref Block remote, nuint remoteCount, nuint flags);
    }
}
#endif
