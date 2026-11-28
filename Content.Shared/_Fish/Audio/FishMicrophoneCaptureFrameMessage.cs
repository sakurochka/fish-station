using System;
using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._Fish.Audio;

/// <summary>
/// Передаёт один кадр микрофона от клиента серверу без привязки к игровому тику.
/// </summary>
public sealed class FishMicrophoneCaptureFrameMessage : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Entity;
    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.UnreliableSequenced;
    public override int SequenceChannel => 1;

    public int Sequence;
    public byte[] Samples = new byte[FishMicrophoneAudioConstants.BytesPerFrame];

    public override int EstimateBufferSize()
    {
        return sizeof(int) + FishMicrophoneAudioConstants.BytesPerFrame;
    }

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Sequence = buffer.ReadInt32();
        Samples = buffer.ReadBytes(FishMicrophoneAudioConstants.BytesPerFrame);
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        if (Samples.Length != FishMicrophoneAudioConstants.BytesPerFrame)
            throw new InvalidOperationException(
                $"Expected {FishMicrophoneAudioConstants.BytesPerFrame} microphone sample bytes.");

        buffer.Write(Sequence);
        buffer.Write(Samples);
    }
}
