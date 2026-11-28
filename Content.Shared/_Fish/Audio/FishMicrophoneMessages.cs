using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;

namespace Content.Shared._Fish.Audio;

/// <summary>
/// Состояние консоли микрофона.
/// </summary>
[Serializable, NetSerializable]
public sealed class FishMicrophoneConsoleInterfaceState : BoundUserInterfaceState
{
    /// <summary>
    /// Доступные для выбора станции и число работающих на них громкоговорителей.
    /// </summary>
    public List<FishMicrophoneStationState> Stations = [];

    /// <summary>
    /// Станция, выбранная на этой консоли.
    /// </summary>
    public NetEntity? SelectedStation;

    /// <summary>
    /// Идёт ли передача с этой консоли.
    /// </summary>
    public bool Broadcasting;

    /// <summary>
    /// Используется ли сейчас другая консоль.
    /// </summary>
    public bool Busy;

    /// <summary>
    /// Количество работающих громкоговорителей выбранной станции.
    /// </summary>
    public int SpeakerCount;

    /// <summary>
    /// Текст состояния для пользователя.
    /// </summary>
    public string Status = string.Empty;
}

/// <summary>
/// Доступная для выбора станция и количество работающих громкоговорителей на ней.
/// </summary>
[Serializable, NetSerializable]
public sealed class FishMicrophoneStationState(NetEntity station, string name, int speakerCount)
{
    /// <summary>
    /// Сетевая сущность станции.
    /// </summary>
    public NetEntity Station = station;

    /// <summary>
    /// Отображаемое название станции.
    /// </summary>
    public string Name = name;

    /// <summary>
    /// Количество работающих громкоговорителей на станции.
    /// </summary>
    public int SpeakerCount = speakerCount;
}

/// <summary>
/// Запрашивает запуск передачи с консоли.
/// </summary>
[Serializable, NetSerializable]
public sealed class FishMicrophoneConsoleStartMessage : BoundUserInterfaceMessage;

/// <summary>
/// Запрашивает остановку передачи с консоли.
/// </summary>
[Serializable, NetSerializable]
public sealed class FishMicrophoneConsoleStopMessage : BoundUserInterfaceMessage;

/// <summary>
/// Запрашивает выбор станции для передачи.
/// </summary>
[Serializable, NetSerializable]
public sealed class FishMicrophoneConsoleSelectStationMessage(NetEntity station) : BoundUserInterfaceMessage
{
    /// <summary>
    /// Сетевая сущность выбранной станции.
    /// </summary>
    public NetEntity Station = station;
}

/// <summary>
/// Общий ключ интерфейса консоли микрофона.
/// </summary>
[Serializable, NetSerializable]
public enum FishMicrophoneConsoleUiKey : byte
{
    Key,
}
