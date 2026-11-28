namespace Content.Shared._Fish.Audio;

/// <summary>
/// Общие параметры кадров тестовой передачи микрофона.
/// </summary>
public static class FishMicrophoneAudioConstants
{
    /// <summary>
    /// Частота дискретизации голосового потока. 16 кГц достаточно для разборчивой речи.
    /// </summary>
    public const int SampleRate = 16_000;

    /// <summary>
    /// Длительность одного сетевого кадра.
    /// </summary>
    public const int FrameDurationMilliseconds = 20;

    /// <summary>
    /// Количество 16-битных моно-сэмплов в одном кадре.
    /// </summary>
    public const int SamplesPerFrame = SampleRate * FrameDurationMilliseconds / 1_000;

    /// <summary>
    /// Количество байт PCM-данных в одном кадре.
    /// </summary>
    public const int BytesPerFrame = SamplesPerFrame * 2;

    /// <summary>
    /// Длительность одного буфера OpenAL при потоковом воспроизведении.
    /// </summary>
    public const int PlaybackBufferMilliseconds = 40;

    /// <summary>
    /// Количество сэмплов в одном буфере OpenAL.
    /// </summary>
    public const int PlaybackBufferSamples = SampleRate * PlaybackBufferMilliseconds / 1_000;

    /// <summary>
    /// Количество буферов OpenAL в очереди источника.
    /// </summary>
    public const int PlaybackBufferCount = 8;

    /// <summary>
    /// Целевой размер клиентского jitter-буфера перед началом воспроизведения.
    /// </summary>
    public const int JitterBufferMilliseconds = 300;

    /// <summary>
    /// Целевой размер клиентского jitter-буфера в сэмплах.
    /// </summary>
    public const int JitterBufferSamples = SampleRate * JitterBufferMilliseconds / 1_000;
}
