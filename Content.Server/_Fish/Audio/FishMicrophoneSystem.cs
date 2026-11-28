using System;
using System.Collections.Generic;
using Content.Server.Administration.Managers;
using Content.Server.Power.Components;
using Content.Server.Station.Systems;
using Content.Shared._Fish.Audio;
using Content.Shared._Sunrise.AnnouncementSpeaker.Components;
using Content.Shared.Administration;
using Content.Shared.Station.Components;
using Content.Shared.UserInterface;
using Robust.Server.GameObjects;
using Robust.Server.Player;
using Robust.Shared.GameObjects;
using Robust.Shared.Enums;
using Robust.Shared.IoC;
using Robust.Shared.Network;
using Robust.Shared.Player;

namespace Content.Server._Fish.Audio;

/// <summary>
/// Принимает голосовой поток и направляет его на громкоговорители выбранной станции.
/// </summary>
public sealed partial class FishMicrophoneSystem : EntitySystem
{
    [Dependency] private IAdminManager _adminManager = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private StationSystem _station = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;

    private ActiveBroadcast? _activeBroadcast;
    private int _nextBroadcastId;

    public override void Initialize()
    {
        base.Initialize();
        _player.PlayerStatusChanged += OnPlayerStatusChanged;

        Subs.BuiEvents<FishMicrophoneConsoleComponent>(FishMicrophoneConsoleUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnConsoleUiOpened);
            subs.Event<FishMicrophoneConsoleSelectStationMessage>(OnSelectStation);
            subs.Event<FishMicrophoneConsoleStartMessage>(OnStartBroadcast);
            subs.Event<FishMicrophoneConsoleStopMessage>(OnStopBroadcast);
        });
    }

    public override void Shutdown()
    {
        _player.PlayerStatusChanged -= OnPlayerStatusChanged;
        _activeBroadcast = null;

        base.Shutdown();
    }

    /// <summary>
    /// Проверяет, сохранил ли пользователь права на передачу.
    /// </summary>
    private bool AdminCanUse(ICommonSession session)
    {
        return _adminManager.HasAdminFlag(session, AdminFlags.Fun);
    }

    /// <summary>
    /// Обновляет интерфейс при его открытии.
    /// </summary>
    private void OnConsoleUiOpened(Entity<FishMicrophoneConsoleComponent> console, ref BoundUIOpenedEvent args)
    {
        UpdateConsoleInterface(console);
    }

    /// <summary>
    /// Проверяет, есть ли на станции работающие громкоговорители.
    /// </summary>
    private List<EntityUid> GetWorkingSpeakers(EntityUid station)
    {
        var speakers = new List<EntityUid>();
        var query = EntityQueryEnumerator<AnnouncementSpeakerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var speaker, out _))
        {
            if (!IsSpeakerWorking(uid, speaker))
                continue;

            if (_station.GetOwningStation(uid) != station)
                continue;

            speakers.Add(uid);
        }

        return speakers;
    }

    private List<FishMicrophoneStationState> GetStationStates()
    {
        var speakerCounts = new Dictionary<EntityUid, int>();
        var query = EntityQueryEnumerator<AnnouncementSpeakerComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var speaker, out _))
        {
            if (!IsSpeakerWorking(uid, speaker) ||
                _station.GetOwningStation(uid) is not { } station)
                continue;

            speakerCounts.TryGetValue(station, out var count);
            speakerCounts[station] = count + 1;
        }

        var stations = new List<FishMicrophoneStationState>();
        foreach (var station in _station.GetStations())
        {
            if (!HasComp<StationDataComponent>(station) ||
                !speakerCounts.TryGetValue(station, out var count))
                continue;

            stations.Add(new FishMicrophoneStationState(
                GetNetEntity(station),
                MetaData(station).EntityName,
                count));
        }

        stations.Sort((left, right) => string.Compare(left.Name, right.Name, StringComparison.CurrentCulture));
        return stations;
    }

    private EntityUid? EnsureSelectedStation(
        Entity<FishMicrophoneConsoleComponent> console,
        List<FishMicrophoneStationState> stations)
    {
        if (console.Comp.SelectedStation is { } selected && IsSelectableStation(selected, stations))
            return selected;

        var owningStation = _station.GetOwningStation(console);
        if (owningStation is { } ownerStation && IsSelectableStation(ownerStation, stations))
            return console.Comp.SelectedStation = ownerStation;

        if (stations.Count == 0 ||
            !TryGetEntity(stations[0].Station, out var firstStation) ||
            firstStation is not { } first)
            return console.Comp.SelectedStation = null;

        return console.Comp.SelectedStation = first;
    }

    private bool IsSelectableStation(EntityUid station, List<FishMicrophoneStationState> stations)
    {
        foreach (var state in stations)
        {
            if (TryGetEntity(state.Station, out var candidate) && candidate == station)
                return true;
        }

        return false;
    }

    private void OnSelectStation(
        Entity<FishMicrophoneConsoleComponent> console,
        ref FishMicrophoneConsoleSelectStationMessage args)
    {
        if (args.Actor is not { Valid: true } actor ||
            !_player.TryGetSessionByEntity(actor, out var session) ||
            !AdminCanUse(session) ||
            !TryGetEntity(args.Station, out var station) ||
            station is not { } selectedStation)
            return;

        var stations = GetStationStates();
        if (!IsSelectableStation(selectedStation, stations))
            return;

        console.Comp.SelectedStation = selectedStation;
        console.Comp.StatusOverride = null;
        UpdateConsoleInterface(console);
    }

    private void OnStartBroadcast(
        Entity<FishMicrophoneConsoleComponent> console,
        ref FishMicrophoneConsoleStartMessage args)
    {
        if (args.Actor is not { Valid: true } actor ||
            !_player.TryGetSessionByEntity(actor, out var session))
            return;

        if (!AdminCanUse(session))
        {
            console.Comp.StatusOverride = Loc.GetString("fish-microphone-console-access-denied");
            UpdateConsoleInterface(console);
            return;
        }

        if (_activeBroadcast != null)
        {
            console.Comp.StatusOverride = Loc.GetString("fish-microphone-console-busy");
            UpdateConsoleInterface(console);
            return;
        }

        var stations = GetStationStates();
        var stationUid = EnsureSelectedStation(console, stations);
        if (stationUid == null)
        {
            console.Comp.StatusOverride = Loc.GetString("fish-microphone-console-no-speaker");
            UpdateConsoleInterface(console);
            return;
        }

        var speakers = GetWorkingSpeakers(stationUid.Value);
        if (speakers.Count == 0)
        {
            console.Comp.StatusOverride = Loc.GetString("fish-microphone-console-no-speaker");
            UpdateConsoleInterface(console);
            return;
        }

        console.Comp.StatusOverride = null;
        _nextBroadcastId = _nextBroadcastId == int.MaxValue ? 1 : _nextBroadcastId + 1;
        _activeBroadcast = new ActiveBroadcast(
            session,
            console.Owner,
            stationUid.Value,
            MetaData(stationUid.Value).EntityName,
            speakers,
            _nextBroadcastId);
        UpdateAllConsoleInterfaces();
    }

    private void OnStopBroadcast(
        Entity<FishMicrophoneConsoleComponent> console,
        ref FishMicrophoneConsoleStopMessage args)
    {
        if (args.Actor is not { Valid: true } actor ||
            !_player.TryGetSessionByEntity(actor, out var session))
            return;

        if (!AdminCanUse(session))
        {
            console.Comp.StatusOverride = Loc.GetString("fish-microphone-console-access-denied");
            UpdateConsoleInterface(console);
            return;
        }

        if (_activeBroadcast is { } active)
            StopBroadcast(active, Loc.GetString("fish-microphone-console-stopped"));
        else
        {
            console.Comp.StatusOverride = Loc.GetString("fish-microphone-console-stopped");
            UpdateConsoleInterface(console);
        }
    }

    private void OnCaptureFrame(FishMicrophoneCaptureFrameMessage msg)
    {
        if (!_player.TryGetSessionByChannel(msg.MsgChannel, out var sender) ||
            _activeBroadcast is not { } active ||
            active.Session.UserId != sender.UserId)
            return;

        if (!AdminCanUse(sender))
        {
            StopBroadcast(active, Loc.GetString("fish-microphone-console-access-denied"));
            return;
        }

        if (msg.Samples.Length != FishMicrophoneAudioConstants.BytesPerFrame ||
            msg.Sequence < active.NextSequence)
            return;

        active.NextSequence = msg.Sequence + 1;

        var speakersChanged = false;
        for (var i = active.Speakers.Count - 1; i >= 0; i--)
        {
            var speakerUid = active.Speakers[i];
            if (!Exists(speakerUid) ||
                !TryComp<AnnouncementSpeakerComponent>(speakerUid, out var speaker) ||
                !IsSpeakerWorking(speakerUid, speaker) ||
                _station.GetOwningStation(speakerUid) != active.Station)
            {
                SendPlaybackStop(active, speakerUid);
                active.Speakers.RemoveAt(i);
                speakersChanged = true;
                continue;
            }

            PlayFrame(speakerUid, active.BroadcastId, msg.Sequence, msg.Samples, speaker);
        }

        if (active.Speakers.Count == 0)
            StopBroadcast(active, Loc.GetString("fish-microphone-console-speaker-unavailable"));
        else if (speakersChanged)
            UpdateAllConsoleInterfaces();
    }

    private void OnStopCapture(FishMicrophoneStopCaptureMessage msg)
    {
        if (_player.TryGetSessionByChannel(msg.MsgChannel, out var session) &&
            _activeBroadcast is { } active &&
            active.Session.UserId == session.UserId)
        {
            StopBroadcast(active, Loc.GetString("fish-microphone-console-stopped"));
        }
    }

    private void OnPlayerStatusChanged(object? sender, SessionStatusEventArgs args)
    {
        if (args.NewStatus != SessionStatus.Disconnected ||
            _activeBroadcast is not { } active ||
            active.Session.UserId != args.Session.UserId)
            return;

        StopBroadcast(active, Loc.GetString("fish-microphone-console-stopped"), sendCapture: false);
    }

    internal static void RegisterNetworkMessages(INetManager netManager)
    {
        netManager.RegisterNetMessage<FishMicrophoneCaptureFrameMessage>(
            OnCaptureFrameNetworkMessage,
            accept: NetMessageAccept.Server);
        netManager.RegisterNetMessage<FishMicrophonePlaybackFrameMessage>(accept: NetMessageAccept.Client);
        netManager.RegisterNetMessage<FishMicrophonePlaybackStopMessage>(accept: NetMessageAccept.Client);
        netManager.RegisterNetMessage<FishMicrophoneStopCaptureMessage>(
            OnStopCaptureNetworkMessage,
            accept: NetMessageAccept.Server);
    }

    private static void OnCaptureFrameNetworkMessage(FishMicrophoneCaptureFrameMessage msg)
    {
        var systemManager = IoCManager.Resolve<IEntitySystemManager>();
        if (systemManager.TryGetEntitySystem<FishMicrophoneSystem>(out var system))
            system.OnCaptureFrame(msg);
    }

    private static void OnStopCaptureNetworkMessage(FishMicrophoneStopCaptureMessage msg)
    {
        var systemManager = IoCManager.Resolve<IEntitySystemManager>();
        if (systemManager.TryGetEntitySystem<FishMicrophoneSystem>(out var system))
            system.OnStopCapture(msg);
    }

    private void PlayFrame(
        EntityUid speakerUid,
        int broadcastId,
        int sequence,
        byte[] samples,
        AnnouncementSpeakerComponent speaker)
    {
        var filter = Filter.Pvs(speakerUid, entityManager: EntityManager);
        var speakerNetEntity = GetNetEntity(speakerUid);
        foreach (var recipient in filter.Recipients)
        {
            _net.ServerSendMessage(new FishMicrophonePlaybackFrameMessage
            {
                Speaker = speakerNetEntity,
                BroadcastId = broadcastId,
                Sequence = sequence,
                Samples = samples,
                MaxDistance = speaker.Range,
                VolumeModifier = speaker.VolumeModifier,
            }, recipient.Channel);
        }
    }

    private void StopBroadcast(ActiveBroadcast active, string status, bool sendCapture = true)
    {
        if (_activeBroadcast != active)
            return;

        _activeBroadcast = null;

        foreach (var speaker in active.Speakers)
        {
            SendPlaybackStop(active, speaker);
        }

        if (sendCapture)
            _net.ServerSendMessage(new FishMicrophoneStopCaptureMessage(), active.Session.Channel);
        UpdateAllConsoleInterfaces(status);
    }

    private void SendPlaybackStop(ActiveBroadcast active, EntityUid speaker)
    {
        if (!Exists(speaker))
            return;

        var filter = Filter.Pvs(speaker, entityManager: EntityManager);
        foreach (var recipient in filter.Recipients)
        {
            _net.ServerSendMessage(new FishMicrophonePlaybackStopMessage
            {
                Speaker = GetNetEntity(speaker),
                BroadcastId = active.BroadcastId,
            }, recipient.Channel);
        }
    }

    private void UpdateConsoleInterface(Entity<FishMicrophoneConsoleComponent> console)
    {
        var stations = GetStationStates();
        var selectedStation = EnsureSelectedStation(console, stations);
        var speakerCount = 0;

        foreach (var station in stations)
        {
            if (selectedStation != null && TryGetEntity(station.Station, out var stationUid) &&
                stationUid == selectedStation)
            {
                speakerCount = station.SpeakerCount;
                break;
            }
        }

        var broadcasting = _activeBroadcast?.Console == console.Owner;
        var busy = _activeBroadcast != null && !broadcasting;
        var status = console.Comp.StatusOverride;
        if (broadcasting && _activeBroadcast is { } active)
        {
            status = Loc.GetString("fish-microphone-console-broadcasting",
                ("station", active.StationName),
                ("speakerCount", active.Speakers.Count));
        }
        else if (busy)
        {
            status = Loc.GetString("fish-microphone-console-busy");
        }
        else if (status == null)
        {
            status = selectedStation == null
                ? Loc.GetString("fish-microphone-console-no-speaker")
                : Loc.GetString("fish-microphone-console-ready",
                    ("station", Name(selectedStation.Value)),
                    ("speakerCount", speakerCount));
        }

        _ui.SetUiState(console.Owner, FishMicrophoneConsoleUiKey.Key, new FishMicrophoneConsoleInterfaceState
        {
            Stations = stations,
            SelectedStation = selectedStation is { } selected ? GetNetEntity(selected) : null,
            Broadcasting = broadcasting,
            Busy = busy,
            SpeakerCount = speakerCount,
            Status = status,
        });
    }

    private void UpdateAllConsoleInterfaces(string? status = null)
    {
        var query = EntityQueryEnumerator<FishMicrophoneConsoleComponent>();
        while (query.MoveNext(out var uid, out var component))
        {
            if (status != null)
                component.StatusOverride = status;

            if (_ui.IsUiOpen(uid, FishMicrophoneConsoleUiKey.Key))
                UpdateConsoleInterface((uid, component));
        }
    }

    private bool IsSpeakerWorking(EntityUid uid, AnnouncementSpeakerComponent speaker)
    {
        if (!speaker.Enabled)
            return false;

        if (!speaker.RequiresPower)
            return true;

        return TryComp<ApcPowerReceiverComponent>(uid, out var receiver) && receiver.Powered;
    }

    private sealed class ActiveBroadcast(
        ICommonSession session,
        EntityUid console,
        EntityUid station,
        string stationName,
        List<EntityUid> speakers,
        int broadcastId)
    {
        public ICommonSession Session { get; } = session;
        public EntityUid Console { get; } = console;
        public EntityUid Station { get; } = station;
        public string StationName { get; } = stationName;
        public List<EntityUid> Speakers { get; } = speakers;
        public int BroadcastId { get; } = broadcastId;
        public int NextSequence;
    }
}
