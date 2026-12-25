using System.Diagnostics;
using AravisBuffer = AravisSharp.Buffer;

namespace AravisSharp.Tests.RedTeam;

/// <summary>
/// Red team of #28 (RT-4), fixed by #34. What follows describes the constructor before the fix.
/// <see cref="AravisBuffer(IntPtr)"/> accepts any non-negative size and
/// passes it to <c>arv_buffer_new_allocate</c>, which allocates with <c>g_malloc</c>
/// (aravis/src/arvbuffer.c:97). <c>g_malloc</c> never returns NULL: when the allocation fails it
/// calls <c>g_error</c>, which aborts the process ("GLib-ERROR ... failed to allocate N bytes",
/// exit 134). So a size the machine cannot provide kills the application instead of throwing,
/// and the "Failed to allocate buffer" branch of the constructor is unreachable. Pre-existing
/// (origin/main has the same constructor); #28 builds its allocated-size record on this
/// constructor and its comment relies on the abort ("g_malloc aborts first").
/// Expected: an exception (<see cref="OutOfMemoryException"/>, <see cref="AravisException"/> or
/// <see cref="ArgumentOutOfRangeException"/>), the process alive.
/// The allocation runs in a child test host, since the failure being shown is the abort itself.
/// </summary>
public class BufferAllocationAbortRedTeamTests
{
    private const string ChildEnvironmentVariable = "ARAVISSHARP_RT4_CHILD";
    private const string ChildMarker = "allocate";
    private static readonly TimeSpan ChildBound = TimeSpan.FromMinutes(3);

    private static readonly string[] InheritedVariablePrefixes =
    {
        "VSTEST_", "TESTINGPLATFORM_", "COVERLET_", "CORECLR_ENABLE_PROFILING", "CORECLR_PROFILER",
        "COR_ENABLE_PROFILING", "COR_PROFILER", "MicrosoftInstrumentationEngine_",
    };

    [Fact]
    public async Task Buffer_SizeTheMachineCannotAllocate_Throws_ProcessSurvives()
    {
        if (!NativeTestEnvironment.IsAravisAvailable || !Environment.Is64BitProcess)
            return;

        string expectedTest = $"{typeof(BufferAllocationAbortRedTeamTests).FullName}.{nameof(Child_AllocatesAnImpossibleSize)}";
        string testAssembly = typeof(BufferAllocationAbortRedTeamTests).Assembly.Location;
        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetDirectoryName(testAssembly)!,
        };
        start.ArgumentList.Add("test");
        start.ArgumentList.Add(testAssembly);
        start.ArgumentList.Add("--filter");
        start.ArgumentList.Add($"FullyQualifiedName={expectedTest}");
        foreach (var key in start.Environment.Keys
                     .Where(key => InheritedVariablePrefixes.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                     .ToList())
            start.Environment.Remove(key);
        start.Environment[ChildEnvironmentVariable] = ChildMarker;
        // "Passed!" below is a localised text of dotnet test.
        start.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en";

        using var child = Process.Start(start)!;
        var stdout = child.StandardOutput.ReadToEndAsync();
        var stderr = child.StandardError.ReadToEndAsync();
        using (var timeout = new CancellationTokenSource(ChildBound))
            await child.WaitForExitAsync(timeout.Token);
        string output = await stdout + await stderr;

        Assert.True(child.ExitCode == 0 && output.Contains("Passed!", StringComparison.Ordinal),
            $"the child test host did not pass the allocation (exit {child.ExitCode}):\n{output}");
    }

    /// <summary>Runs only in the child test host; a no-op elsewhere.</summary>
    [Fact]
    public void Child_AllocatesAnImpossibleSize()
    {
        if (Environment.GetEnvironmentVariable(ChildEnvironmentVariable) != ChildMarker)
            return;

        var thrown = Record.Exception(() => new AravisBuffer(new IntPtr(long.MaxValue)).Dispose());

        Assert.True(thrown is OutOfMemoryException or AravisException or ArgumentOutOfRangeException,
            $"expected a managed refusal, got {thrown?.GetType().Name ?? "no exception"}");
    }
}
