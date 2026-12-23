using AravisSharp.GenICam;

namespace AravisSharp.Tests;

/// <summary>
/// Issue #22, AC-1 and AC-2: <c>GenICamNode</c> could not be obtained by a user (internal
/// constructor, no public member returning one), so it left the public API, and the
/// <c>GenICamNodeType</c> enum that only its stub <c>NodeType</c> used was deleted.
/// </summary>
public class PublicSurfaceTests
{
    [Fact]
    public void GenICamNode_IsNotVisibleOutsideTheAssembly()
    {
        // typeof, through InternalsVisibleTo: a renamed or deleted class fails to compile here
        // instead of passing silently.
        Assert.False(typeof(GenICamNode).IsVisible);
    }

    [Fact]
    public void GenICamNodeType_IsDeleted()
    {
        var assembly = typeof(Camera).Assembly;

        // The lookup is by name, so it is checked against a name that must resolve: the
        // namespace and assembly are the right ones.
        Assert.NotNull(assembly.GetType("AravisSharp.GenICam.FeatureType"));
        Assert.Null(assembly.GetType("AravisSharp.GenICam.GenICamNodeType"));
        // Nor back under another namespace.
        Assert.DoesNotContain(assembly.GetExportedTypes(),
            t => t.Name is "GenICamNodeType" or "GenICamNode");
    }
}
