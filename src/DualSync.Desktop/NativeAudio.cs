using System.Diagnostics;
using System.Text.Json;
using DualSync.Core;
using DualSync.Devices;

namespace DualSync.Desktop;

internal sealed class DeviceList : IAudioEndpointSource
{
    private readonly AudioEndpointDescriptor[] _devices;
    private sealed record Device(string Id, string Name, bool IsDefault);

    internal DeviceList(string json)
    {
        var items = JsonSerializer.Deserialize<Device[]>(json) ?? [];
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (items.Any(d => d is null || string.IsNullOrWhiteSpace(d.Id) || d.Id.Contains('\0') ||
            string.IsNullOrWhiteSpace(d.Name) || !ids.Add(d.Id)))
            throw new InvalidDataException("The audio server returned ambiguous devices.");
        _devices = items.Select(d => new AudioEndpointDescriptor(d.Id, d.Name, null,
            AudioEndpointState.Active, AudioEndpointTransport.Unknown, d.IsDefault)).ToArray();
        if (_devices.Count(d => d.IsDefault) != 1)
            throw new InvalidOperationException("Choose a default audio output in system settings, then refresh.");
    }

    public IReadOnlyList<AudioEndpointDescriptor> EnumerateRenderEndpoints() => _devices;
    public AudioEndpointDescriptor Primary => _devices.Single(d => d.IsDefault);

    public string[] Route(string expectedPrimary, string[] extra)
    {
        if (Primary.Id != expectedPrimary)
            throw new InvalidOperationException("Your default output changed. Refresh and check your selection.");
        if (extra.Length == 0)
            throw new InvalidOperationException("Choose at least one extra output.");
        var selection = new AudioDeviceSelectionService(this);
        if (!selection.TrySetSelection(extra, out var error))
            throw new InvalidOperationException(error);
        if (extra.Any(id => !_devices.Any(d => d.Id == id)))
            throw new InvalidOperationException("An output changed. Refresh and select the device again.");
        return [expectedPrimary, .. extra];
    }
}

// The helper owns the native streams. EOF on its private stdin requests cleanup even if the GUI dies.
internal sealed class NativeAudio : IAsyncDisposable
{
    private readonly Process _process;
    private readonly Task<string> _errors;
    private bool _disposed;

    private NativeAudio(string command, params string[] args)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "dualsync-audio");
        if (!File.Exists(path))
            throw new FileNotFoundException("Build the audio helper on Linux or macOS. On Windows use DualSync.App.");
        var start = new ProcessStartInfo(path)
        {
            UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        start.ArgumentList.Add(command);
        foreach (var arg in args) start.ArgumentList.Add(arg);
        _process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start audio helper.");
        _errors = _process.StandardError.ReadToEndAsync();
    }

    public bool Exited => _process.HasExited;

    public static async Task<DeviceList> DiscoverAsync(CancellationToken token)
    {
        await using var audio = new NativeAudio("list");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        var json = await audio._process.StandardOutput.ReadToEndAsync(timeout.Token);
        await audio._process.WaitForExitAsync(timeout.Token);
        if (audio._process.ExitCode != 0) throw new IOException(await audio.ErrorAsync());
        return new DeviceList(json);
    }

    public static async Task<NativeAudio> StartAsync(string primary, string[] extra, CancellationToken token)
    {
        var snapshot = await DiscoverAsync(token);
        var audio = new NativeAudio("route", snapshot.Route(primary, extra));
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            var response = await audio._process.StandardOutput.ReadLineAsync(timeout.Token);
            if (response != "READY")
                throw new IOException(await audio.ErrorAsync().WaitAsync(timeout.Token));
            return audio;
        }
        catch
        {
            await audio.DisposeAsync();
            throw;
        }
    }

    public async Task<string> ErrorAsync()
    {
        var detail = (await _errors).Trim();
        return detail.Length == 0 ? "Audio stopped. Check the selected devices and refresh." : detail;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        using var child = _process;
        child.StandardInput.Close();
        try
        {
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        catch (TimeoutException)
        {
            if (!child.HasExited) child.Kill();
            await child.WaitForExitAsync();
            throw new IOException("Audio cleanup timed out. Check your system output.");
        }
    }
}
