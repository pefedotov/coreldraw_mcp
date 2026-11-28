using CorelMcp.Json;
using CorelMcp.Tools;
using Xunit;

namespace CorelMcpAddon.Tests
{
    /// <summary>
    /// The parts of the shared shape selector that do not need CorelDRAW: parsing and validating
    /// the "indices" argument. The COM-side resolution is exercised manually in CorelDRAW.
    /// </summary>
    public class ShapeTargetTests
    {
        [Fact]
        public void ParseIndices_Absent_ReturnsNull()
        {
            Assert.Null(ShapeTarget.ParseIndices(new JsonObject()));
            Assert.Null(ShapeTarget.ParseIndices(null));
        }

        [Fact]
        public void ParseIndices_DedupesAndKeepsFirstSeenOrder()
        {
            var args = new JsonObject { ["indices"] = new JsonArray(3, 1, 3, 2) };

            Assert.Equal(new[] { 3, 1, 2 }, ShapeTarget.ParseIndices(args));
        }

        [Fact]
        public void ParseIndices_AcceptsNumericStrings()
        {
            var args = new JsonObject { ["indices"] = new JsonArray("2", "1") };

            Assert.Equal(new[] { 2, 1 }, ShapeTarget.ParseIndices(args));
        }

        [Fact]
        public void ParseIndices_EmptyArray_Throws()
        {
            var args = new JsonObject { ["indices"] = new JsonArray() };

            Assert.Throws<ToolArgumentException>(() => ShapeTarget.ParseIndices(args));
        }

        [Fact]
        public void ParseIndices_NotAnArray_Throws()
        {
            var args = new JsonObject { ["indices"] = "1,2" };

            Assert.Throws<ToolArgumentException>(() => ShapeTarget.ParseIndices(args));
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-2)]
        public void ParseIndices_NotOneBased_Throws(int value)
        {
            var args = new JsonObject { ["indices"] = new JsonArray(value) };

            Assert.Throws<ToolArgumentException>(() => ShapeTarget.ParseIndices(args));
        }

        [Fact]
        public void ParseIndices_NonNumeric_Throws()
        {
            var args = new JsonObject { ["indices"] = new JsonArray(JsonValue.Null) };

            Assert.Throws<ToolArgumentException>(() => ShapeTarget.ParseIndices(args));
        }
    }
}
