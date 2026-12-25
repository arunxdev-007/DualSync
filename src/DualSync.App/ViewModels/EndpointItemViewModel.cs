using System.Windows.Media;
using DualSync.App.Controls;
using DualSync.Core;

namespace DualSync.App.ViewModels;

public sealed class EndpointItemViewModel(AudioEndpointDescriptor endpoint, bool isSelected) : ObservableObject
{
    private AudioEndpointDescriptor _endpoint = endpoint;
    private bool _isSelected = isSelected;
    private bool _isNewlyDiscovered;

    public string Id => _endpoint.Id;

    public string Name => _endpoint.Name;

    public AudioEndpointState State => _endpoint.State;

    public bool IsDefault => _endpoint.IsDefault;

    public bool IsSelectable => _endpoint.CanSelectAsAdditionalOutput;

    public bool IsUnavailable => State != AudioEndpointState.Active;

    public bool IsBluetooth => Transport == AudioEndpointTransport.Bluetooth;

    public AudioEndpointTransport Transport => _endpoint.Transport;

    public Geometry IconGeometry => IsBluetooth || StatusIcons.LooksLikeHeadphones(Name)
        ? StatusIcons.Headphones
        : StatusIcons.Speaker;

    public string TransportLabel => Transport switch
    {
        AudioEndpointTransport.Bluetooth => "Bluetooth wireless",
        _ => IsDefault ? "System default audio" : "Local audio output"
    };

    public bool IsNewlyDiscovered
    {
        get => _isNewlyDiscovered;
        set => SetProperty(ref _isNewlyDiscovered, value);
    }

    public bool IsSelected
    {
        get => _isSelected;
        set => SetProperty(ref _isSelected, value);
    }

    public string StateLabel => State switch
    {
        AudioEndpointState.Active => IsDefault ? "Primary output" : "Available",
        AudioEndpointState.Disabled => "Disabled",
        AudioEndpointState.NotPresent => "Not present",
        AudioEndpointState.Unplugged => "Disconnected",
        _ => "Status unavailable"
    };

    public void Update(AudioEndpointDescriptor endpoint, bool isSelected)
    {
        var changed = _endpoint != endpoint;
        _endpoint = endpoint;
        IsSelected = isSelected;
        if (!changed)
        {
            return;
        }
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(IsDefault));
        OnPropertyChanged(nameof(IsSelectable));
        OnPropertyChanged(nameof(IsUnavailable));
        OnPropertyChanged(nameof(IsBluetooth));
        OnPropertyChanged(nameof(Transport));
        OnPropertyChanged(nameof(TransportLabel));
        OnPropertyChanged(nameof(IconGeometry));
        OnPropertyChanged(nameof(StateLabel));
    }
}
