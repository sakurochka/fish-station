using System;
using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._Fish.Audio;

/// <summary>
/// Передаёт кадр микрофона клиентам рядом с игровым громкоговорителем.
/// </summary>
public sealed class FishMicrophonePlaybackFrameMessage : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Entity;
    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.Unreliable;

    public NetEntity Speaker;
    public int BroadcastId;
    public int Sequence;
    public byte[] Samples = new byte[FishMicrophoneAudioConstants.BytesPerFrame];
    public float MaxDistance;
    public float VolumeModifier;

    public override int EstimateBufferSize()
    {
        return sizeof(int) * 3
               + sizeof(float) * 2
               + FishMicrophoneAudioConstants.BytesPerFrame;
    }

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Speaker = buffer.ReadNetEntity();
        BroadcastId = buffer.ReadInt32();
        Sequence = buffer.ReadInt32();
        MaxDistance = buffer.ReadFloat();
        VolumeModifier = buffer.ReadFloat();
        Samples = buffer.ReadBytes(FishMicrophoneAudioConstants.BytesPerFrame);
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        if (Samples.Length != FishMicrophoneAudioConstants.BytesPerFrame)
            throw new InvalidOperationException(
                $"Expected {FishMicrophoneAudioConstants.BytesPerFrame} microphone sample bytes.");

        buffer.Write(Speaker);
        buffer.Write(BroadcastId);
        buffer.Write(Sequence);
        buffer.Write(MaxDistance);
        buffer.Write(VolumeModifier);
        buffer.Write(Samples);
    }
}
