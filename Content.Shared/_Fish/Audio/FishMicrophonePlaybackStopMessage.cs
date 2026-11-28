using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._Fish.Audio;

/// <summary>
/// Останавливает воспроизведение указанной передачи у громкоговорителя.
/// </summary>
public sealed class FishMicrophonePlaybackStopMessage : NetMessage
{
    public override MsgGroups MsgGroup => MsgGroups.Command;

    public NetEntity Speaker;
    public int BroadcastId;

    public override int EstimateBufferSize()
    {
        return sizeof(int) * 2;
    }

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Speaker = buffer.ReadNetEntity();
        BroadcastId = buffer.ReadInt32();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(Speaker);
        buffer.Write(BroadcastId);
    }
}
