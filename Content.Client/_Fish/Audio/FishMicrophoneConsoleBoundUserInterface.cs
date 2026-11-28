using Content.Shared._Fish.Audio;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;

namespace Content.Client._Fish.Audio;

/// <summary>
/// Клиентский интерфейс консоли микрофона.
/// </summary>
public sealed class FishMicrophoneConsoleBoundUserInterface(EntityUid owner, Enum uiKey)
    : BoundUserInterface(owner, uiKey)
{
    private FishMicrophoneConsoleWindow? _window;
    private FishMicrophoneClientSystem? _microphone;
    private bool _broadcasting;
    private bool _busy;
    private bool _startPending;

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<FishMicrophoneConsoleWindow>();
        _microphone = IoCManager.Resolve<IEntitySystemManager>().GetEntitySystem<FishMicrophoneClientSystem>();

        _window.ToggleButton.OnPressed += OnTogglePressed;
        _window.StationSelector.OnItemSelected += OnStationSelected;
        _microphone.CaptureStopped += OnCaptureStopped;
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is not FishMicrophoneConsoleInterfaceState microphoneState || _window == null)
            return;

        _broadcasting = microphoneState.Broadcasting;
        _busy = microphoneState.Busy;
        _window.StatusLabel.Text = microphoneState.Status;
        _window.ToggleButton.Text = Loc.GetString(_broadcasting
            ? "fish-microphone-console-stop"
            : "fish-microphone-console-start");
        _window.ToggleButton.Disabled = _startPending ||
                                        (_busy || (!_broadcasting && microphoneState.SpeakerCount == 0));
        _window.StationSelector.Disabled = _broadcasting || _busy || microphoneState.Stations.Count < 2;

        _window.StationSelector.Clear();
        for (var i = 0; i < microphoneState.Stations.Count; i++)
        {
            var station = microphoneState.Stations[i];
            _window.StationSelector.AddItem(station.Name);
            _window.StationSelector.SetItemMetadata(i, station.Station);

            if (station.Station == microphoneState.SelectedStation)
                _window.StationSelector.Select(i);
        }

        if (_broadcasting && _startPending && _microphone != null && !_microphone.IsCapturing)
        {
            _startPending = false;
            if (!_microphone.TryStartCapture())
            {
                _window.StatusLabel.Text = Loc.GetString("fish-microphone-console-capture-unavailable");
                _window.ToggleButton.Disabled = true;
                SendMessage(new FishMicrophoneConsoleStopMessage());
            }
        }
        else if (!_broadcasting && !_busy)
        {
            _startPending = false;
            _microphone?.StopCapture();
        }
        else if (_microphone?.IsCapturing == true)
        {
            _startPending = false;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _microphone != null)
            _microphone.CaptureStopped -= OnCaptureStopped;

        base.Dispose(disposing);
    }

    private void OnTogglePressed(BaseButton.ButtonEventArgs args)
    {
        if (_broadcasting)
        {
            _microphone?.StopCapture();
            SendMessage(new FishMicrophoneConsoleStopMessage());
            return;
        }

        if (_busy)
            return;

        _startPending = true;
        if (_window != null)
            _window.ToggleButton.Disabled = true;
        SendMessage(new FishMicrophoneConsoleStartMessage());
    }

    private void OnStationSelected(OptionButton.ItemSelectedEventArgs args)
    {
        if (_window?.StationSelector.GetItemMetadata(args.Id) is not NetEntity station)
            return;

        _window.StationSelector.Select(args.Id);
        SendMessage(new FishMicrophoneConsoleSelectStationMessage(station));
    }

    private void OnCaptureStopped(string status)
    {
        if (_window != null)
            _window.StatusLabel.Text = status;

        _broadcasting = false;
        SendMessage(new FishMicrophoneConsoleStopMessage());
    }
}
