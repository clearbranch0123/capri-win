using Capri.Desktop.Core.Ipc;
using Xunit;

namespace Capri.Desktop.Tests;

public sealed class TempAttachmentTrackerTests
{
    [Fact]
    public void DeleteIfTemp_And_CleanupAll_Delete_Only_Tracked_Temp_Files()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"capri_tmp_tracker_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var tempPng1 = Path.Combine(dir, "snip1.png");
            var tempPng2 = Path.Combine(dir, "snip2.png");
            var userFile = Path.Combine(dir, "user_notes.txt");
            File.WriteAllText(tempPng1, "png1");
            File.WriteAllText(tempPng2, "png2");
            File.WriteAllText(userFile, "keep me");

            var tracker = new TempAttachmentTracker();
            tracker.RegisterTempFile(tempPng1);
            tracker.RegisterTempFile(tempPng2);

            Assert.True(tracker.IsTracked(tempPng1));
            Assert.False(tracker.IsTracked(userFile));

            // User-selected file MUST NOT be deleted
            Assert.False(tracker.DeleteIfTemp(userFile));
            Assert.True(File.Exists(userFile));

            // Tracked temp file IS deleted and removed
            Assert.True(tracker.DeleteIfTemp(tempPng1));
            Assert.False(File.Exists(tempPng1));
            Assert.False(tracker.IsTracked(tempPng1));
            Assert.Equal(1, tracker.Count);

            // CleanupAll deletes remaining tracked temp files only
            Assert.Equal(1, tracker.CleanupAll());
            Assert.False(File.Exists(tempPng2));
            Assert.True(File.Exists(userFile));
            Assert.Equal(0, tracker.Count);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void DeleteIfTemp_And_DiscardTempFile_Retain_Locked_File_Until_Unlocked()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"capri_tmp_lock_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var lockedPng = Path.Combine(dir, "locked_snip.png");
            var rejectedPng = Path.Combine(dir, "rejected_snip.png");
            File.WriteAllText(lockedPng, "locked");
            File.WriteAllText(rejectedPng, "rejected");

            var tracker = new TempAttachmentTracker();

            // 1. DiscardTempFile removes unlocked rejected temp file immediately
            Assert.True(tracker.DiscardTempFile(rejectedPng));
            Assert.False(File.Exists(rejectedPng));
            Assert.Equal(0, tracker.Count);

            // 2. Temporarily locked file remains tracked after failed delete and succeeds on retry
            using (var stream = new FileStream(lockedPng, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.False(tracker.DiscardTempFile(lockedPng));
                Assert.True(File.Exists(lockedPng));
                Assert.True(tracker.IsTracked(lockedPng));
                Assert.Equal(0, tracker.CleanupAll());
                Assert.True(tracker.IsTracked(lockedPng));
                Assert.Equal(1, tracker.Count);
            }

            // Unlocked now: retry CleanupAll deletes cleanly
            Assert.Equal(1, tracker.CleanupAll());
            Assert.False(File.Exists(lockedPng));
            Assert.Equal(0, tracker.Count);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
