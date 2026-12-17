using AravisSharp;
using AravisSharp.Native;
using AravisSharp.Utilities;
using AravisSharp.Examples;

// Suppress GLib warnings about interrupted poll calls during device scanning
Environment.SetEnvironmentVariable("G_MESSAGES_DEBUG", "");

// Optional: --device <id> names the camera the examples open (see CameraPicker). Without it,
// or ARAVIS_EXAMPLE_DEVICE_ID, the examples ask which camera to open: on a shared network the
// first camera Aravis enumerates may belong to another application.
for (int i = 0; i < args.Length; i++)
{
    string? value = null;
    if (args[i] == "--device")
        value = i + 1 < args.Length ? args[++i] : null;
    else if (args[i].StartsWith("--device=", StringComparison.Ordinal))
        value = args[i]["--device=".Length..];
    else
        continue;

    if (string.IsNullOrWhiteSpace(value))
    {
        // Explicit intent that cannot be honoured: stop rather than fall back to a prompt
        Console.WriteLine("--device needs a device ID, e.g. --device \"<device id>\".");
        return;
    }
    CameraPicker.CommandLineDeviceId = value;
}

// Optional: AravisSharp registers its native library resolver automatically (module
// initializer). The explicit call is harmless and kept for older versions of the package.
AravisLibrary.RegisterResolver();

// Display platform information
Console.WriteLine("=== AravisSharp Platform Information ===");
Console.WriteLine(AravisLibrary.GetPlatformInfo());
Console.WriteLine($"\nAravis Library: {AravisLibrary.GetLibraryName()}");
Console.Write("Aravis Status: ");

if (AravisLibrary.IsAravisAvailable())
{
    Console.WriteLine($"✓ Available ({AravisLibrary.GetNativeVersion()})\n");
}
else
{
    Console.WriteLine("✗ Not Found\n");
    Console.WriteLine(AravisLibrary.GetInstallationInstructions());
    Console.WriteLine("\nPlease install Aravis and restart the application.");
    return;
}

// Diagnostic: show which Aravis interfaces are active
Console.WriteLine("=== Aravis Interfaces ===");
try
{
    var nInterfaces = AravisNative.arv_get_n_interfaces();
    Console.WriteLine($"Number of interfaces: {nInterfaces}");
    for (uint i = 0; i < nInterfaces; i++)
    {
        var idPtr = AravisNative.arv_get_interface_id(i);
        var id = idPtr != IntPtr.Zero ? System.Runtime.InteropServices.Marshal.PtrToStringUTF8(idPtr) : "(null)";
        Console.WriteLine($"  [{i}] {id}");
    }
}
catch (Exception ex)
{
    Console.WriteLine($"  Error querying interfaces: {ex.Message}");
}

CameraDiscovery.UpdateDeviceList();
var deviceCount = CameraDiscovery.GetDeviceCount();
Console.WriteLine($"\nDevices found: {deviceCount}\n");

Console.WriteLine("=== AravisSharp Demo Menu ===\n");
Console.WriteLine("1. Run binding verification tests");
Console.WriteLine("2. Run camera capture demo");
Console.WriteLine("3. Continuous acquisition example");
Console.WriteLine("4. Triggered acquisition example");
Console.WriteLine("5. Feature access example");
Console.WriteLine("6. GenICam node map demo (simple)");
Console.WriteLine("7. GenICam explorer (interactive)");
Console.WriteLine("8. Feature browser (comprehensive)");
Console.WriteLine("9. Simple feature lister (debug)");
Console.WriteLine("10. Feature overview (detailed)");
Console.WriteLine("11. Quick feature demo (recommended)");
Console.WriteLine("12. Multi-camera software-trigger acquisition check");
Console.WriteLine("13. GigE Vision diagnostic tool");
Console.WriteLine("14. GigE camera network configurator (subnet / IP setup)");
Console.WriteLine("15. JPEG export with ImageSharp (sample)");
Console.WriteLine("16. Frame to an OpenCV Mat with OpenCvSharp (sample)");
Console.WriteLine("0. Exit");
Console.Write("\nChoice: ");

var choice = Console.ReadLine();

// A device ID given with --device or ARAVIS_EXAMPLE_DEVICE_ID may not exist: report it
// instead of crashing with a stack trace.
try
{
    switch (choice)
    {
        case "1":
            BindingTests.Run();
            break;
        case "2":
            RunCameraDemo();
            break;
        case "3":
            ContinuousAcquisitionExample.Run();
            break;
        case "4":
            TriggeredAcquisitionExample.Run();
            break;
        case "5":
            FeatureAccessExample.Run();
            break;
        case "6":
            SimpleNodeMapDemo.Run();
            break;
        case "7":
            GenICamExplorerExample.Run();
            break;
        case "8":
            FeatureBrowserExample.Run();
            break;
        case "9":
            SimpleFeatureListerExample.Run();
            break;
        case "10":
            FeatureOverviewExample.Run();
            break;
        case "11":
            QuickFeatureDemoExample.Run();
            break;
        case "12":
            MultiCameraSoftwareTriggerCheckExample.Run();
            break;
        case "13":
            GigEDiagnosticExample.Run();
            break;
        case "14":
            CameraNetworkConfiguratorExample.Run();
            break;
        case "15":
            ImageSharpJpegExample.Run();
            break;
        case "16":
            OpenCvSharpMatExample.Run();
            break;
        case "0":
            return;
        default:
            Console.WriteLine("Invalid choice!");
            return;
    }
}
catch (AravisException ex)
{
    Console.WriteLine($"\nAravis error: {ex.Message}");
}

static void RunCameraDemo()
{
    Console.WriteLine("\n=== Aravis Camera Demo ===\n");

try
{
    // Discover all available cameras
    Console.WriteLine("Discovering cameras...");
    var cameras = CameraDiscovery.DiscoverCameras();

    if (cameras.Count == 0 && !CameraPicker.HasExplicitDeviceId)
    {
        Console.WriteLine("No cameras found!");
        Console.WriteLine("\nMake sure:");
        Console.WriteLine("  - Aravis library is installed (libaravis-0.8.so)");
        Console.WriteLine("  - Camera is connected (USB3/GigE)");
        Console.WriteLine("  - Proper permissions are set for USB/network devices");
        return;
    }

    // Ask which camera to open (never "the first camera": on a shared network it may
    // belong to another application)
    var deviceId = CameraPicker.Choose(cameras);
    if (deviceId == null)
        return;

    Console.WriteLine("Connecting to the selected camera...");
    using var camera = new Camera(deviceId);
    
    Console.WriteLine($"Connected to: {camera.GetVendorName()} {camera.GetModelName()}");
    Console.WriteLine($"Serial Number: {camera.GetSerialNumber()}");
    
    try
    {
        Console.WriteLine($"Device ID: {camera.GetDeviceId()}");
    }
    catch
    {
        // Device ID not supported on all cameras
    }
    Console.WriteLine();
    
    // Get camera capabilities
    var (minWidth, maxWidth) = camera.GetWidthBounds();
    var (minHeight, maxHeight) = camera.GetHeightBounds();
    Console.WriteLine($"Sensor Size: {maxWidth} x {maxHeight}");
    
    var (x, y, width, height) = camera.GetRegion();
    Console.WriteLine($"Current ROI: {width} x {height} at ({x}, {y})");
    
    Console.WriteLine($"Pixel Format: {camera.GetPixelFormat()}");
    
    var (minExp, maxExp) = camera.GetExposureTimeBounds();
    var currentExp = camera.GetExposureTime();
    Console.WriteLine($"Exposure Time: {currentExp:F2} µs (Range: {minExp:F2} - {maxExp:F2})");
    
    var (minGain, maxGain) = camera.GetGainBounds();
    var currentGain = camera.GetGain();
    Console.WriteLine($"Gain: {currentGain:F2} (Range: {minGain:F2} - {maxGain:F2})");
    
    var currentFps = camera.GetFrameRate();
    Console.WriteLine($"Frame Rate: {currentFps:F2} fps\n");

    // --- GigE Vision: negotiate optimal packet size BEFORE creating stream ---
    if (camera.IsGigEVisionDevice())
    {
        Console.WriteLine("[GigE] Detected GigE Vision camera");
        try
        {
            camera.GvAutoPacketSize();
            var gvPacketSize = camera.GvGetPacketSize();
            Console.WriteLine($"[GigE] Negotiated packet size: {gvPacketSize} bytes");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[GigE] Warning: Auto packet size failed: {ex.Message}");
            try { camera.GvSetPacketSize(1500); } catch { }
        }
    }

    // Configure camera for acquisition
    Console.WriteLine("Configuring camera for acquisition...");
    
    // Reduce frame rate to avoid USB bandwidth issues
    try
    {
        camera.SetFrameRate(30.0); // Lower frame rate for USB3
        Console.WriteLine($"Set frame rate to 30 fps");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Could not set frame rate: {ex.Message}");
    }
    
    // Set exposure time to 10ms (10000 microseconds)
    camera.SetExposureTime(10000);
    Console.WriteLine($"Set exposure time to 10 ms");
    
    // Get the actual payload size from the camera
    int payloadSize;
    try
    {
        payloadSize = (int)camera.GetPayloadSize();
        Console.WriteLine($"Payload size: {payloadSize} bytes");
    }
    catch
    {
        // Fallback: try device feature, then calculate
        try
        {
            using var device = camera.GetDevice();
            payloadSize = (int)device.GetIntegerFeature("PayloadSize");
            Console.WriteLine($"Payload size (from device): {payloadSize} bytes");
        }
        catch
        {
            payloadSize = width * height * 2;
            Console.WriteLine($"Using calculated payload size: {payloadSize} bytes");
        }
    }
    
    // Create stream
    Console.WriteLine("Creating stream...");
    using var stream = camera.CreateStream();

    // --- GigE Vision: configure stream for reliable high-throughput transfer ---
    if (camera.IsGigEVisionDevice())
    {
        stream.ConfigureGigEDefaults(socketBufferSizeMB: 4);
        Console.WriteLine($"[GigE] Stream configured with {stream.GetSocketBufferSize()} byte socket buffer");
    }
    
    // Allocate and push buffers (use exact payload size)
    const int numBuffers = 10; // More buffers for USB3
    var buffers = new List<AravisSharp.Buffer>();
    
    Console.WriteLine($"Allocating {numBuffers} buffers of {payloadSize} bytes each...");
    for (int i = 0; i < numBuffers; i++)
    {
        var buffer = new AravisSharp.Buffer(new IntPtr(payloadSize));
        buffers.Add(buffer);
        stream.PushBuffer(buffer);
    }

    // Start acquisition
    Console.WriteLine("Starting acquisition...\n");
    camera.StartAcquisition();

    // Acquire frames
    const int framesToAcquire = 10;
    Console.WriteLine($"Acquiring {framesToAcquire} frames...\n");
    
    bool firstFrameSaved = false;
    
    for (int i = 0; i < framesToAcquire; i++)
    {
        // Pop buffer with 2 second timeout
        var buffer = stream.PopBuffer(2000);
        
        if (buffer != null)
        {
            if (buffer.Status == ArvBufferStatus.Success)
            {
                Console.WriteLine($"Frame {i + 1}/{framesToAcquire}:");
                Console.WriteLine($"  Frame ID: {buffer.FrameId}");
                Console.WriteLine($"  Timestamp: {buffer.Timestamp} ns");
                Console.WriteLine($"  Size: {buffer.Width} x {buffer.Height}");
                Console.WriteLine($"  Pixel Format: 0x{buffer.PixelFormat:X8}");
                
                var (data, size) = buffer.GetData();
                Console.WriteLine($"  Data Size: {size} bytes");
                
                // Save first frame as PNG
                if (!firstFrameSaved)
                {
                    var filename = "captured_frame.png";
                    ImageHelper.SaveToPng(buffer, filename);
                    Console.WriteLine($"  ✓ Saved to {filename}");
                    firstFrameSaved = true;
                }
            }
            else
            {
                Console.WriteLine($"Frame {i + 1}/{framesToAcquire}: Failed - Status: {buffer.Status}");
            }
            
            // Push buffer back to stream for reuse
            stream.PushBuffer(buffer);
        }
        else
        {
            Console.WriteLine($"Frame {i + 1}/{framesToAcquire}: Timeout!");
        }
    }

    // Stop acquisition
    Console.WriteLine("\nStopping acquisition...");
    camera.StopAcquisition();
    
    // The stream owns queued buffers after PushBuffer(); these wrappers are already detached.
    foreach (var buf in buffers)
        buf.Dispose();
    
    // Get statistics
    var (completed, failures, underruns) = stream.GetStatistics();
    Console.WriteLine($"\nStream Statistics:");
    Console.WriteLine($"  Completed Buffers: {completed}");
    Console.WriteLine($"  Failures: {failures}");
    Console.WriteLine($"  Underruns: {underruns}");

    // GigE-specific statistics
    if (camera.IsGigEVisionDevice())
    {
        try
        {
            var (port, resent, missing) = stream.GetGigEStatistics();
            Console.WriteLine($"\n[GigE] Stream Statistics:");
            Console.WriteLine($"  Stream port: {port}");
            Console.WriteLine($"  Resent packets: {resent}");
            Console.WriteLine($"  Missing packets: {missing}");
            if (missing > 0)
            {
                Console.WriteLine("\n[GigE] Packet loss detected! Try:");
                Console.WriteLine("  1. Check Windows Firewall - allow the application through");
                Console.WriteLine("  2. Enable Jumbo Frames on your NIC (9000+ MTU)");
                Console.WriteLine("  3. Disable any VPN or network filtering software");
                Console.WriteLine("  4. Connect camera directly to NIC (avoid switches)");
            }
        }
        catch { }
    }
    
    Console.WriteLine("\nAcquisition completed!");
    Console.WriteLine("\nNote: on Linux, if a USB3 camera cannot be opened or streams no frames:");
    Console.WriteLine("  1. Run ./setup-usb-permissions.sh (installs the Aravis udev rules, uaccess)");
    Console.WriteLine("  2. Unplug and replug the camera; no group membership or logout is needed");
}
catch (AravisException ex)
{
    Console.WriteLine($"\nAravis Error: {ex.Message}");
    Console.WriteLine("\nTroubleshooting:");
    Console.WriteLine("  - Install Aravis: sudo apt-get install libaravis-0.8-0");
    Console.WriteLine("  - Check camera connection and power");
    Console.WriteLine("  - For GigE cameras, check network settings");
    Console.WriteLine("  - For USB3 cameras, check USB permissions");
}
catch (Exception ex)
{
    Console.WriteLine($"\nUnexpected Error: {ex.Message}");
    Console.WriteLine(ex.StackTrace);
}
}
