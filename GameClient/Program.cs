using GameClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Runtime.InteropServices;

if (OperatingSystem.IsWindows())
{
    // Ensure native physical resolution even when launched via `dotnet GameClient.dll`.
    WinDpi.EnablePerMonitorV2();
}

// Set before SDL creates its first window: prevent Windows DPI virtualization
// from stretching a low-resolution framebuffer on high-DPI monitors.
if (OperatingSystem.IsWindows())
    Environment.SetEnvironmentVariable("SDL_WINDOWS_DPI_AWARENESS", "permonitorv2");

var renderTest = args.FirstOrDefault(arg => arg.StartsWith("--map-render-test=", StringComparison.Ordinal));
if (renderTest is not null)
{
    using var test = new MapRenderComparison(renderTest["--map-render-test=".Length..],
        !args.Contains("--map-render-quick", StringComparer.Ordinal));
    test.Run();
    return;
}

const string windowedArg = "--windowed";
const string windowNumberArg = "--player-window=";
bool windowed = args.Contains(windowedArg, StringComparer.Ordinal);
var playerWindow = args.FirstOrDefault(arg => arg.StartsWith(windowNumberArg, StringComparison.Ordinal));
int? windowNumber = null;
if (playerWindow is not null && int.TryParse(playerWindow.AsSpan(windowNumberArg.Length), out int number) &&
    number is >= 1 and <= 4)
    windowNumber = number;

var hostArgs = args.Where(arg => arg != windowedArg &&
    !arg.StartsWith(windowNumberArg, StringComparison.Ordinal)).ToArray();
var builder = Host.CreateApplicationBuilder(hostArgs);
if (windowNumber.HasValue)
{
    // The development account is shared. Local multiplayer needs a separate guest per window.
    builder.Configuration["AutoLoginDev"] = "false";
}

builder.Services.AddSingleton(services => new GameClient.GameClient(
    "http://localhost:5285", services.GetRequiredService<ILogger<GameClient.GameClient>>()));
builder.Services.AddHostedService<DevAuthWorker>();

var host = builder.Build();
await using var hostLifetime = (IAsyncDisposable)host;

try
{
    // SDL expects the game window to be created on the main thread on macOS.
    host.Start();
    using var game = new GameClient.Client(
        host.Services.GetRequiredService<GameClient.GameClient>(), windowed, windowNumber);
    game.Run();
}
finally
{
    await host.StopAsync();
}

static partial class WinDpi
{
    private static readonly IntPtr PerMonitorAwareV2 = new(-4);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr value);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    public static void EnablePerMonitorV2()
    {
        try
        {
            if (!SetProcessDpiAwarenessContext(PerMonitorAwareV2))
                SetProcessDPIAware();
        }
        catch
        {
            // Ignore on older Windows versions lacking the API.
        }
    }
}
