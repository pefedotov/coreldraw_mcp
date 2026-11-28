using CorelMcp.Tools;
using Xunit;

namespace CorelMcpAddon.Tests
{
    /// <summary>The preview cache and the revision that invalidates it; no CorelDRAW needed.</summary>
    // PreviewCache is process-wide static state; run the classes that touch it sequentially so
    // one test's Clear() cannot pull entries out from under another (xUnit parallelises classes).
    [Collection("PreviewCache")]
    public class PreviewCacheTests
    {
        private static PreviewCacheEntry Entry(string key, int bytes = 10)
        {
            return new PreviewCacheEntry
            {
                Key = key,
                Path = "C:\\preview\\" + key + ".png",
                Mime = "image/png",
                Bytes = new byte[bytes],
                Width = 120,
                Height = 120
            };
        }

        [Fact]
        public void PutAndTryGetRoundTrip()
        {
            PreviewCache.Clear();
            PreviewCache.Put(Entry("a"));

            PreviewCacheEntry entry;
            Assert.True(PreviewCache.TryGet("a", out entry));
            Assert.Equal("C:\\preview\\a.png", entry.Path);
            Assert.False(PreviewCache.TryGet("missing", out entry));
        }

        [Fact]
        public void LruEvictsTheOldestWhenCountIsExceeded()
        {
            PreviewCache.Clear();
            for (var i = 0; i < PreviewCache.MaxEntries; i++) PreviewCache.Put(Entry("k" + i));
            PreviewCache.Put(Entry("new"));

            PreviewCacheEntry entry;
            Assert.False(PreviewCache.TryGet("k0", out entry));
            Assert.True(PreviewCache.TryGet("k1", out entry));
            Assert.True(PreviewCache.TryGet("new", out entry));
        }

        [Fact]
        public void TryGetRefreshesTheLruPosition()
        {
            PreviewCache.Clear();
            for (var i = 0; i < PreviewCache.MaxEntries; i++) PreviewCache.Put(Entry("k" + i));

            PreviewCacheEntry entry;
            Assert.True(PreviewCache.TryGet("k0", out entry));
            PreviewCache.Put(Entry("new"));

            Assert.True(PreviewCache.TryGet("k0", out entry));
            Assert.False(PreviewCache.TryGet("k1", out entry));
        }

        [Fact]
        public void OversizedEntryIsNotCached()
        {
            PreviewCache.Clear();
            PreviewCache.Put(Entry("huge", PreviewCache.MaxEntryBytes + 1));

            PreviewCacheEntry entry;
            Assert.False(PreviewCache.TryGet("huge", out entry));
        }

        [Fact]
        public void ByteBudgetEvictsOldEntries()
        {
            PreviewCache.Clear();
            var sevenMb = 7 * 1024 * 1024;
            for (var i = 0; i < 4; i++) PreviewCache.Put(Entry("b" + i, sevenMb));

            PreviewCacheEntry entry;
            Assert.False(PreviewCache.TryGet("b0", out entry));
            Assert.True(PreviewCache.TryGet("b1", out entry));
            Assert.True(PreviewCache.TryGet("b3", out entry));
        }

        [Fact]
        public void ClearRemovesEverything()
        {
            PreviewCache.Clear();
            PreviewCache.Put(Entry("a"));
            PreviewCache.Clear();

            PreviewCacheEntry entry;
            Assert.False(PreviewCache.TryGet("a", out entry));
        }

        [Fact]
        public void HashIsStableAndDistinct()
        {
            Assert.Equal(PreviewCache.Hash("same"), PreviewCache.Hash("same"));
            Assert.NotEqual(PreviewCache.Hash("one"), PreviewCache.Hash("two"));
            Assert.Equal(16, PreviewCache.Hash("x").Length);
        }

        [Fact]
        public void BumpRevisionIsMonotonicAndClears()
        {
            PreviewCache.Clear();
            PreviewCache.Put(Entry("a"));
            var before = PreviewCache.Revision;

            PreviewCache.BumpRevision();

            Assert.True(PreviewCache.Revision > before);
            PreviewCacheEntry entry;
            Assert.False(PreviewCache.TryGet("a", out entry));
        }

        [Fact]
        public void ManualChangeIsReportedOnceThenCleared()
        {
            PreviewCache.Clear();
            PreviewCache.TakePreviewNotice(); // baseline

            PreviewCache.MarkDocumentChanged(true);

            var first = PreviewCache.TakePreviewNotice();
            Assert.True(first.ChangedSinceLastPreview);
            Assert.True(first.ManualEditSinceLastPreview);

            var second = PreviewCache.TakePreviewNotice();
            Assert.False(second.ChangedSinceLastPreview);
            Assert.False(second.ManualEditSinceLastPreview);
        }

        [Fact]
        public void ChangeDuringAnMcpCallIsNotReportedAsManual()
        {
            PreviewCache.TakePreviewNotice(); // baseline

            PreviewCache.BeginToolCall();
            try
            {
                Assert.True(PreviewCache.IsMcpCallActive);
                PreviewCache.MarkDocumentChanged(!PreviewCache.IsMcpCallActive);
            }
            finally
            {
                PreviewCache.EndToolCall();
            }

            var notice = PreviewCache.TakePreviewNotice();
            Assert.True(notice.ChangedSinceLastPreview);
            Assert.False(notice.ManualEditSinceLastPreview);
        }

        [Fact]
        public void McpBumpIsAChangeButNotAManualEdit()
        {
            PreviewCache.TakePreviewNotice(); // baseline

            PreviewCache.BumpRevision();

            var notice = PreviewCache.TakePreviewNotice();
            Assert.True(notice.ChangedSinceLastPreview);
            Assert.False(notice.ManualEditSinceLastPreview);
        }

        [Theory]
        [InlineData("preview", true)]
        [InlineData("get_document_state", true)]
        [InlineData("list_shapes", true)]
        [InlineData("server_status", true)]
        [InlineData("export_png", true)]
        [InlineData("select_shapes", true)]
        [InlineData("clear_selection", true)]
        [InlineData("set_active_page", true)]
        [InlineData("set_zoom", true)]
        [InlineData("set_fill_color", false)]
        [InlineData("create_rectangle", false)]
        [InlineData("batch", false)]
        [InlineData("open_document", false)]
        public void ClassifiesToolsAsCacheNeutral(string name, bool neutral)
        {
            Assert.Equal(neutral, PreviewCache.IsCacheNeutral(name));
        }
    }
}
