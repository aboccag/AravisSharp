using System.Reflection;
using System.Xml.Linq;
using AravisSharp.Utilities;

namespace AravisSharp.Tests;

/// <summary>
/// Issue #26, AC-1 and AC-2: the package has no NuGet dependency, and JPEG export left
/// <see cref="ImageHelper"/> (it is a sample of AravisSharp.Examples now). Every other export
/// and helper keeps its signature.
/// </summary>
public class PackageDependencyTests
{
    [Fact]
    public void LibraryAssembly_ReferencesNoImagingLibrary()
    {
        var references = typeof(Camera).Assembly.GetReferencedAssemblies()
            .Select(name => name.Name ?? "")
            .Where(name => name.StartsWith("SixLabors", StringComparison.OrdinalIgnoreCase)
                        || name.StartsWith("OpenCvSharp", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Empty(references);
    }

    [Fact]
    public void LibraryProject_HasNoPackageReference()
    {
        // The assembly check above misses a reference that no code calls: read the project too.
        var project = XDocument.Load(Path.Combine(FindRepositoryRoot(), "AravisSharp", "AravisSharp.csproj"));

        var packages = project.Descendants()
            .Where(element => element.Name.LocalName == "PackageReference")
            .Select(element => (string?)element.Attribute("Include") ?? "?")
            .ToList();

        Assert.Empty(packages);
    }

    [Fact]
    public void ImageHelper_PublicMethods_AreTheExportsAndHelpersWithoutJpeg()
    {
        var methods = typeof(ImageHelper)
            .GetMethods(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Select(method => $"{method.ReturnType.Name} {method.Name}({string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name))})")
            .Order(StringComparer.Ordinal)
            .ToList();

        string[] expected =
        [
            "Boolean IsBayerFormat(UInt32)",
            "Boolean IsColorFormat(UInt32)",
            "Boolean IsMonoFormat(UInt32)",
            "Byte[] DemosaicBayer8(ReadOnlySpan`1, Int32, Int32, UInt32)",
            "Int32 CalculateBufferSize(Int32, Int32, UInt32)",
            "Int32 GetBytesPerPixel(UInt32)",
            "String GetPixelFormatName(UInt32)",
            "Void SaveToPgm(Buffer, String)",
            "Void SaveToPng(Buffer, String)",
            "Void SaveToRawFile(Buffer, String)",
        ];
        Assert.Equal(expected.Order(StringComparer.Ordinal), methods);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AravisSharp.slnx")))
                return directory.FullName;
        }

        throw new InvalidOperationException($"AravisSharp.slnx not found above {AppContext.BaseDirectory}.");
    }
}
