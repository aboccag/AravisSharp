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
        // The assembly check above misses a reference that no code calls: read the project
        // too, and the MSBuild files it imports implicitly from its folder up to the root.
        string root = FindRepositoryRoot();
        var files = new List<string> { Path.Combine(root, "AravisSharp", "AravisSharp.csproj") };
        foreach (var directory in new[] { Path.Combine(root, "AravisSharp"), root })
            foreach (var name in new[] { "Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props" })
                if (File.Exists(Path.Combine(directory, name)))
                    files.Add(Path.Combine(directory, name));

        var packages = files
            .SelectMany(file => XDocument.Load(file).Descendants()
                // Items only: PackageVersion is also the package's version property.
                .Where(element => element.Parent?.Name.LocalName == "ItemGroup"
                               && element.Name.LocalName is "PackageReference" or "PackageVersion" or "GlobalPackageReference")
                .Select(element => $"{Path.GetFileName(file)}: {(string?)element.Attribute("Include") ?? (string?)element.Attribute("Update") ?? "?"}"))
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
            if (File.Exists(Path.Combine(directory.FullName, "AravisSharp", "AravisSharp.csproj")))
                return directory.FullName;
        }

        throw new InvalidOperationException($"AravisSharp/AravisSharp.csproj not found above {AppContext.BaseDirectory}.");
    }
}
