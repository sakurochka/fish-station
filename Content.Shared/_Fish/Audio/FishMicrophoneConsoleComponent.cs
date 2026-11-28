using Robust.Shared.GameObjects;

namespace Content.Shared._Fish.Audio;

/// <summary>
/// Хранит выбор станции для консоли микрофона.
/// </summary>
[RegisterComponent]
public sealed partial class FishMicrophoneConsoleComponent : Component
{
    /// <summary>
    /// Выбранная для передачи станция.
    /// </summary>
    public EntityUid? SelectedStation;

    /// <summary>
    /// Одноразовое сообщение, которое показывается в интерфейсе после отказа.
    /// </summary>
    public string? StatusOverride;
}
