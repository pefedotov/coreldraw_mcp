using System;
using CorelMcp;
using Xunit;

namespace CorelMcpAddon.Tests
{
    public class LogTests
    {
        /// <summary>
        /// File writes happen on a background thread, but the in-memory snapshot (what server_log
        /// and the docker panel read) must see a line the moment it is logged.
        /// </summary>
        [Fact]
        public void Snapshot_SeesTheLineImmediately()
        {
            var marker = "unit-test-" + Guid.NewGuid().ToString("N");

            Log.Info(marker);

            Assert.Contains(Log.Snapshot(), line => line.Contains(marker));
        }
    }
}
