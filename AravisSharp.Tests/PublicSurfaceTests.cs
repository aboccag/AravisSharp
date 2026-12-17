namespace AravisSharp.Tests;

/// <summary>
/// Issue #22, AC-1 and AC-2: <c>GenICamNode</c> could not be obtained by a user (internal
/// constructor, no public member returning one), so it left the public API, and the
/// <c>GenICamNodeType</c> enum that only its stub <c>NodeType</c> used was deleted.
/// </summary>
public class PublicSurfaceTests
{
    [Theory]
    [InlineData("AravisSharp.GenICam.GenICamNode")]
    [InlineData("AravisSharp.GenICam.GenICamNodeType")]
    public void UnreachableGenICamType_IsNotPublic(string typeName)
    {
        // Looked up by name: the test compiles whether the type is internal or deleted.
        var type = typeof(Camera).Assembly.GetType(typeName);

        Assert.False(type?.IsVisible ?? false, $"{typeName} is still visible outside AravisSharp.");
    }
}
