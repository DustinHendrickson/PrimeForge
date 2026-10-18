using Xunit;

namespace PrimeForge.Tests.Unit;

[Trait("Category", "Unit")]
public class SemanticEdgeCypherTests
{
    [Theory]
    [InlineData("IS", "IS")]
    [InlineData("possession_of", "POSSESSION_OF")]
    [InlineData("on(thing, surface)", "ON_THING_SURFACE")]
    [InlineData("1st", "R_1ST")]
    [InlineData("IS]->(x) DETACH DELETE x //", "IS_X_DETACH_DELETE_X")]
    public void ToRelationshipType_ProducesSafeIdentifiers(string primeType, string expected)
    {
        Assert.Equal(expected, SemanticEdgeCypher.ToRelationshipType(primeType));
    }

    [Fact]
    public void ToRelationshipType_RejectsUnmappableInput()
    {
        Assert.Throws<ArgumentException>(() => SemanticEdgeCypher.ToRelationshipType("()"));
    }
}
