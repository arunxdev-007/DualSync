using System.Windows.Media;
using DualSync.App.Controls;
using DualSync.Audio;
using DualSync.Core;

namespace DualSync.App.ViewModels;

public sealed class OutputRouteViewModel : ObservableObject
{
    private const double NominalBufferCapacityFrames = 24_000.0;
    private readonly Action<string, AudioOutputSettings> _apply;
    private AudioOutputStatus _status;
    private bool _applyingStatus;
    private bool _isBluetooth;

    public OutputRouteViewModel(AudioOutputStatus status, AudioRoutingCoordinator coordinator, bool isBluetooth = false)
        : this(status, (id, settings) => coordinator.SetOutputSettings(id, settings), isBluetooth) { }

    internal OutputRouteViewModel(AudioOutputStatus status, Action<string, AudioOutputSettings> apply, bool isBluetooth = false)
    {
        _status = status;
        _apply = apply;
        _isBluetooth = isBluetooth;
        ResetVolumeCommand = new RelayCommand(_ => VolumePercent = 100);
        ResetDelayCommand = new RelayCommand(_ => DelayMilliseconds = 0);
    }

    public string EndpointId => _status.EndpointId;

    public string EndpointName => _status.EndpointName;

    public AudioOutputWorkerState State => _status.State;

    public bool IsRunning => State == AudioOutputWorkerState.Running;

    public bool IsStarting => State == AudioOutputWorkerState.Starting;

    public bool IsFaulted => State == AudioOutputWorkerState.Faulted;

    public bool IsBluetooth
    {
        get => _isBluetooth;
        set
        {
            if (SetProperty(ref _isBluetooth, value))
            {
                OnPropertyChanged(nameof(IconGeometry));
            }
        }
    }

    public Geometry IconGeometry => IsBluetooth || StatusIcons.LooksLikeHeadphones(EndpointName)
        ? StatusIcons.Headphones
        : StatusIcons.Speaker;

    public RelayCommand ResetVolumeCommand { get; }

    public RelayCommand ResetDelayCommand { get; }

    public string StateLabel => State switch
    {
        AudioOutputWorkerState.Running => IsMuted ? "Muted" : "Connected",
        AudioOutputWorkerState.Faulted => "Reconnecting",
        AudioOutputWorkerState.Starting => "Connecting",
        _ => "Stopped"
    };

    public int VolumePercent
    {
        get => (int)Math.Round(_status.Settings.Volume * 100);
        set => UpdateSettings(new AudioOutputSettings(
            Math.Clamp(value, 0, 100) / 100.0,
            _status.Settings.IsMuted,
            _status.Settings.DelayOffset));
    }

    public double EffectiveGain => IsRunning && !IsMuted ? Math.Clamp(_status.Settings.Volume, 0.0, 1.0) : 0.0;

    public bool IsMuted
    {
        get => _status.Settings.IsMuted;
        set => UpdateSettings(new AudioOutputSettings(
            _status.Settings.Volume,
            value,
            _status.Settings.DelayOffset));
    }

    public double DelayMilliseconds
    {
        get => _status.Settings.DelayOffset.TotalMilliseconds;
        set => UpdateSettings(new AudioOutputSettings(
            _status.Settings.Volume,
            _status.Settings.IsMuted,
            TimeSpan.FromMilliseconds(Math.Clamp(value, 0, AudioOutputSettings.MaximumDelayOffset.TotalMilliseconds))));
    }

    public bool HasDelay => DelayMilliseconds >= 1.0;

    public string DelayText => $"{DelayMilliseconds:0} ms";

    public string VolumeText => $"{VolumePercent}%";

    public int BufferedFrames => _status.Metrics.BufferedFrames;

    public double BufferRatio => Math.Clamp(BufferedFrames / NominalBufferCapacityFrames, 0.0, 1.0);

    public long DroppedFrames => _status.Metrics.DroppedFrames;

    public long UnderrunFrames => _status.Metrics.UnderrunFrames;

    public string FailureText => _status.Failure?.Message ?? string.Empty;

    public bool HasFailure => _status.Failure is not null;

    public string BufferText => $"{BufferedFrames:N0} frames buffered";

    public void Update(AudioOutputStatus status, bool? isBluetooth = null)
    {
        if (!string.Equals(status.EndpointId, EndpointId, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Output status belongs to a different endpoint.", nameof(status));
        }

        _applyingStatus = true;
        _status = status;
        if (isBluetooth.HasValue)
        {
            _isBluetooth = isBluetooth.Value;
        }
        OnPropertyChanged(string.Empty);
        _applyingStatus = false;
    }

    private void UpdateSettings(AudioOutputSettings settings)
    {
        if (_applyingStatus || settings == _status.Settings)
        {
            return;
        }

        _apply(EndpointId, settings);
        _status = _status with { Settings = settings };
        OnPropertyChanged(nameof(VolumePercent));
        OnPropertyChanged(nameof(VolumeText));
        OnPropertyChanged(nameof(EffectiveGain));
        OnPropertyChanged(nameof(IsMuted));
        OnPropertyChanged(nameof(StateLabel));
        OnPropertyChanged(nameof(DelayMilliseconds));
        OnPropertyChanged(nameof(DelayText));
        OnPropertyChanged(nameof(HasDelay));
    }
}
