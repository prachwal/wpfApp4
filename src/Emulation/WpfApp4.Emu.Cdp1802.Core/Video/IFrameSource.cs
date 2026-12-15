namespace Embersail.Core.Video;

/// <summary>Source of presentation updates consumed by a host.</summary>
public interface IFrameSource
{
    /// <summary>Captures the changes accumulated since the previous successful capture.</summary>
    /// <param name="update">The captured frame, or <see langword="null"/> when nothing changed.</param>
    /// <returns><see langword="true"/> when an update was produced.</returns>
    bool TryCaptureFrame(out FrameUpdate? update);
}
