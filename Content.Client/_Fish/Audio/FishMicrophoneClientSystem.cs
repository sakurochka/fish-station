using System;
using System.Collections.Generic;
using Content.Shared._Fish.Audio;
using Robust.Client.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Log;
using Robust.Shared.Network;

namespace Content.Client._Fish.Audio;

/// <summary>
/// Захватывает микрофон и воспроизводит поток у громкоговорителей станции.
/// </summary>
public sealed partial class FishMicrophoneClientSystem : EntitySystem
{
    private const int SampleRate = FishMicrophoneAudioConstants.SampleRate;
    private const int SamplesPerFrame = FishMicrophoneAudioConstants.SamplesPerFrame;
    private const int BytesPerFrame = FishMicrophoneAudioConstants.BytesPerFrame;
    private const int CaptureBufferSamples = SampleRate * 2;
    private const int MaximumConcealedFrames = 5;

    [Dependency] private IAudioManager _audioManager = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private IClientNetManager _netManager = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private readonly short[] _captureSamples = new short[SamplesPerFrame];
    private readonly short[] _decodedSamples = new short[SamplesPerFrame];
    private readonly List<EntityUid> _stalePlaybackSpeakers = new();
    private readonly Dictionary<EntityUid, PlaybackState> _playbacks = new();

    private ISawmill _sawmill = default!;
    private IAudioCapture? _capture;
    private int _sequence;

    /// <summary>
    /// Уведомляет открытый интерфейс, если захват остановился из-за ошибки устройства.
    /// </summary>
    public event Action<string>? CaptureStopped;

    /// <summary>
    /// Возвращает, запущен ли сейчас захват микрофона.
    /// </summary>
    public bool IsCapturing => _capture != null;

    public override void Initialize()
    {
        base.Initialize();

        _sawmill = Logger.GetSawmill("fish_microphone");
    }

    public override void Shutdown()
    {
        StopCapture();
        StopPlayback();
        CaptureStopped = null;

        base.Shutdown();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        CaptureFrames();
        UpdatePlayback();
    }

    /// <summary>
    /// Открывает устройство захвата звука и запускает запись.
    /// </summary>
    public bool TryStartCapture()
    {
        if (_capture != null)
            return true;

        try
        {
            _capture = _audioManager.CreateAudioCapture(SampleRate, CaptureBufferSamples);
            if (_capture == null)
                return false;

            _capture.Start();
        }
        catch (Exception exception)
        {
            _sawmill.Error($"Failed to start microphone capture: {exception}");
            StopCapture();
            return false;
        }

        _sequence = 0;
        return true;
    }

    /// <summary>
    /// Останавливает захват и освобождает устройство микрофона.
    /// </summary>
    public void StopCapture()
    {
        if (_capture == null)
            return;

        var capture = _capture;
        _capture = null;

        try
        {
            capture.Stop();
        }
        finally
        {
            capture.Dispose();
        }
    }

    private void CaptureFrames()
    {
        if (_capture == null)
            return;

        try
        {
            while (_capture is { AvailableSamples: >= SamplesPerFrame })
            {
                var captured = _capture.CaptureSamples(_captureSamples);
                if (captured != SamplesPerFrame)
                    break;

                var encodedSamples = new byte[BytesPerFrame];
                for (var i = 0; i < SamplesPerFrame; i++)
                {
                    var sample = _captureSamples[i];
                    encodedSamples[i * 2] = unchecked((byte) sample);
                    encodedSamples[i * 2 + 1] = unchecked((byte) (sample >> 8));
                }

                _netManager.ClientSendMessage(new FishMicrophoneCaptureFrameMessage
                {
                    Sequence = _sequence++,
                    Samples = encodedSamples,
                });
            }
        }
        catch (Exception exception)
        {
            _sawmill.Error($"Microphone capture failed: {exception}");
            StopCapture();
            _netManager.ClientSendMessage(new FishMicrophoneStopCaptureMessage());
            CaptureStopped?.Invoke(Loc.GetString("fish-microphone-console-capture-error"));
        }
    }

    private void OnPlaybackFrame(FishMicrophonePlaybackFrameMessage ev)
    {
        if (ev.Samples.Length != BytesPerFrame || ev.Sequence < 0)
            return;

        var speaker = GetEntity(ev.Speaker);
        if (!Exists(speaker) || !HasComp<TransformComponent>(speaker))
            return;

        try
        {
            if (!_playbacks.TryGetValue(speaker, out var playback) ||
                playback.BroadcastId != ev.BroadcastId)
            {
                StopPlayback(speaker);
                var source = _audioManager.CreateAudioStreamSource(
                    SampleRate,
                    FishMicrophoneAudioConstants.PlaybackBufferCount,
                    FishMicrophoneAudioConstants.PlaybackBufferSamples);

                if (source == null)
                    return;

                source.Global = false;
                source.Looping = false;
                playback = new PlaybackState(source, ev.BroadcastId);
                _playbacks[speaker] = playback;
            }

            playback.Source.MaxDistance = _audio.GetAudioDistance(ev.MaxDistance);
            playback.Source.Volume = ev.VolumeModifier <= 0f
                ? float.NegativeInfinity
                : SharedAudioSystem.GainToVolume(ev.VolumeModifier);

            if (!playback.HasSequence)
            {
                playback.NextSequence = ev.Sequence;
                playback.HasSequence = true;
            }

            if (ev.Sequence < playback.NextSequence)
                return;

            if (playback.HasLastSamples)
            {
                var missingFrames = Math.Min(ev.Sequence - playback.NextSequence, MaximumConcealedFrames);
                for (var i = 0; i < missingFrames; i++)
                {
                    QueuePlaybackSamples(playback, playback.LastSamples);
                }
            }

            for (var i = 0; i < SamplesPerFrame; i++)
            {
                _decodedSamples[i] = unchecked((short) (ev.Samples[i * 2] | (ev.Samples[i * 2 + 1] << 8)));
            }

            QueuePlaybackSamples(playback, _decodedSamples);
            _decodedSamples.CopyTo(playback.LastSamples, 0);
            playback.HasLastSamples = true;
            playback.NextSequence = ev.Sequence + 1;
        }
        catch (Exception exception)
        {
            _sawmill.Error($"Failed to play microphone frame: {exception}");
            StopPlayback(speaker);
        }
    }

    private void QueuePlaybackSamples(PlaybackState playback, ReadOnlySpan<short> samples)
    {
        if (playback.Started)
        {
            playback.Source.WriteSamples(samples);
            return;
        }

        AppendJitterSamples(playback, samples);
        if (playback.JitterCount < FishMicrophoneAudioConstants.JitterBufferSamples)
            return;

        playback.Started = true;
        playback.Source.WriteSamples(playback.JitterSamples.AsSpan(0, playback.JitterCount));
        playback.JitterCount = 0;
    }

    private static void AppendJitterSamples(PlaybackState playback, ReadOnlySpan<short> samples)
    {
        var required = playback.JitterCount + samples.Length;
        if (required > playback.JitterSamples.Length)
        {
            var newSize = Math.Max(required, playback.JitterSamples.Length * 2);
            Array.Resize(ref playback.JitterSamples, newSize);
        }

        samples.CopyTo(playback.JitterSamples.AsSpan(playback.JitterCount));
        playback.JitterCount = required;
    }

    private void UpdatePlayback()
    {
        _stalePlaybackSpeakers.Clear();
        foreach (var (speaker, playback) in _playbacks)
        {
            if (!Exists(speaker) || !TryComp(speaker, out TransformComponent? transform))
            {
                _stalePlaybackSpeakers.Add(speaker);
                continue;
            }

            playback.Source.Position = _transform.GetWorldPosition(transform);
            playback.Source.Update();
        }

        foreach (var speaker in _stalePlaybackSpeakers)
        {
            StopPlayback(speaker);
        }
    }

    private void OnPlaybackStop(FishMicrophonePlaybackStopMessage msg)
    {
        var speaker = GetEntity(msg.Speaker);
        if (!_playbacks.TryGetValue(speaker, out var playback) ||
            playback.BroadcastId != msg.BroadcastId)
            return;

        StopPlayback(speaker);
    }

    private void StopPlayback(EntityUid speaker)
    {
        if (!_playbacks.Remove(speaker, out var playback))
            return;

        DisposePlayback(playback);
    }

    private void StopPlayback()
    {
        foreach (var playback in _playbacks.Values)
        {
            DisposePlayback(playback);
        }

        _playbacks.Clear();
    }

    private static void DisposePlayback(PlaybackState playback)
    {
        try
        {
            playback.Source.Flush();
        }
        finally
        {
            playback.Source.Dispose();
        }
    }

    private void OnServerStopCapture(FishMicrophoneStopCaptureMessage msg)
    {
        StopCapture();
    }

    internal static void RegisterNetworkMessages(IClientNetManager netManager)
    {
        netManager.RegisterNetMessage<FishMicrophoneCaptureFrameMessage>(
            accept: NetMessageAccept.Server);
        netManager.RegisterNetMessage<FishMicrophonePlaybackFrameMessage>(
            OnPlaybackFrameNetworkMessage,
            accept: NetMessageAccept.Client);
        netManager.RegisterNetMessage<FishMicrophonePlaybackStopMessage>(
            OnPlaybackStopNetworkMessage,
            accept: NetMessageAccept.Client);
        netManager.RegisterNetMessage<FishMicrophoneStopCaptureMessage>(
            OnServerStopCaptureNetworkMessage,
            accept: NetMessageAccept.Client);
    }

    private static void OnPlaybackFrameNetworkMessage(FishMicrophonePlaybackFrameMessage msg)
    {
        var systemManager = IoCManager.Resolve<IEntitySystemManager>();
        if (systemManager.TryGetEntitySystem<FishMicrophoneClientSystem>(out var system))
            system.OnPlaybackFrame(msg);
    }

    private static void OnPlaybackStopNetworkMessage(FishMicrophonePlaybackStopMessage msg)
    {
        var systemManager = IoCManager.Resolve<IEntitySystemManager>();
        if (systemManager.TryGetEntitySystem<FishMicrophoneClientSystem>(out var system))
            system.OnPlaybackStop(msg);
    }

    private static void OnServerStopCaptureNetworkMessage(FishMicrophoneStopCaptureMessage msg)
    {
        var systemManager = IoCManager.Resolve<IEntitySystemManager>();
        if (systemManager.TryGetEntitySystem<FishMicrophoneClientSystem>(out var system))
            system.OnServerStopCapture(msg);
    }

    private sealed class PlaybackState(IAudioStreamSource source, int broadcastId)
    {
        public IAudioStreamSource Source { get; } = source;
        public int BroadcastId { get; } = broadcastId;
        public short[] JitterSamples = new short[FishMicrophoneAudioConstants.JitterBufferSamples + SamplesPerFrame * 4];
        public readonly short[] LastSamples = new short[SamplesPerFrame];
        public int JitterCount;
        public int NextSequence;
        public bool Started;
        public bool HasSequence;
        public bool HasLastSamples;
    }
}
