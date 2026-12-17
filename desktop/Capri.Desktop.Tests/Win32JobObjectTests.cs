using System.Diagnostics;
using Capri.Desktop.Core.Native;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class Win32JobObjectTests
{
    [Fact]
    public void JobObject_StructSize_Is_Valid_And_Kills_Assigned_Child_On_Dispose()
    {
        if (Environment.Is64BitProcess)
        {
            Assert.Equal(144, Win32JobObject.ExtendedLimitStructSize);
        }

        using var job = new Win32JobObject();
        using var proc = Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = "-NoProfile -Command \"Start-Sleep -Seconds 30\"",
            UseShellExecute = false,
            CreateNoWindow = true,
        });

        Assert.NotNull(proc);
        job.AssignProcess(proc);
        Assert.False(proc.HasExited);

        job.Dispose();
        bool exited = proc.WaitForExit(3000);
        Assert.True(exited, "Assigned child process did not terminate when Job Object was closed.");
    }
}
