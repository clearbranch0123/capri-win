using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Capri.Desktop.Core.Native;

public static class Win32PipeSecurity
{
    public const string OwnerOnlySddl = "D:(A;;GA;;;OW)(A;;GA;;;BA)(A;;GA;;;SY)";

    private const uint SDDL_REVISION_1 = 1;
    private const uint PIPE_ACCESS_DUPLEX = 0x00000003;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint PIPE_TYPE_BYTE = 0x00000000;
    private const uint PIPE_READMODE_BYTE = 0x00000000;
    private const uint PIPE_WAIT = 0x00000000;
    private const uint PIPE_REJECT_REMOTE_CLIENTS = 0x00000008;

    private static readonly IntPtr INVALID_HANDLE_VALUE = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public uint nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bInheritHandle;
    }

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
        string StringSecurityDescriptor,
        uint StringRevision,
        out IntPtr SecurityDescriptor,
        out uint SecurityDescriptorSize);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateNamedPipeW(
        string lpName,
        uint dwOpenMode,
        uint dwPipeMode,
        uint nMaxInstances,
        uint nOutBufferSize,
        uint nInBufferSize,
        uint nDefaultTimeOut,
        ref SECURITY_ATTRIBUTES lpSecurityAttributes);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    /// <summary>
    /// Creates an asynchronous server Named Pipe strictly enforcing owner-only SDDL DACL and
    /// PIPE_REJECT_REMOTE_CLIENTS. Throws Win32Exception on any failure (never falls back to null ACL).
    /// </summary>
    public static NamedPipeServerStream CreateFailClosedServerPipe(
        string pipeName,
        int maxInstances = 8,
        int outBufferSize = 65536,
        int inBufferSize = 65536,
        string? sddlOverride = null)
    {
        var fullPath = Win32PipeNames.FormatWin32PipePath(pipeName);
        var sddl = string.IsNullOrWhiteSpace(sddlOverride) ? OwnerOnlySddl : sddlOverride;

        IntPtr sd = IntPtr.Zero;
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl, SDDL_REVISION_1, out sd, out _) || sd == IntPtr.Zero)
        {
            var err = Marshal.GetLastWin32Error();
            throw new Win32Exception(err, $"Fail-closed pipe ACL build failed for '{fullPath}' (SDDL error {err}).");
        }

        try
        {
            var sa = new SECURITY_ATTRIBUTES
            {
                nLength = (uint)Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
                lpSecurityDescriptor = sd,
                bInheritHandle = false,
            };

            IntPtr hPipe = CreateNamedPipeW(
                fullPath,
                PIPE_ACCESS_DUPLEX | FILE_FLAG_OVERLAPPED,
                PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT | PIPE_REJECT_REMOTE_CLIENTS,
                (uint)maxInstances,
                (uint)outBufferSize,
                (uint)inBufferSize,
                0,
                ref sa);

            if (hPipe == IntPtr.Zero || hPipe == INVALID_HANDLE_VALUE)
            {
                var err = Marshal.GetLastWin32Error();
                throw new Win32Exception(err, $"CreateNamedPipeW failed for '{fullPath}' (Win32 error {err}).");
            }

            SafePipeHandle? safeHandle = null;
            try
            {
                safeHandle = new SafePipeHandle(hPipe, ownsHandle: true);
                return new NamedPipeServerStream(
                    PipeDirection.InOut,
                    isAsync: true,
                    isConnected: false,
                    safePipeHandle: safeHandle);
            }
            catch
            {
                if (safeHandle is not null)
                {
                    safeHandle.Dispose();
                }
                else
                {
                    CloseHandle(hPipe);
                }
                throw;
            }
        }
        finally
        {
            if (sd != IntPtr.Zero)
            {
                LocalFree(sd);
            }
        }
    }
}
