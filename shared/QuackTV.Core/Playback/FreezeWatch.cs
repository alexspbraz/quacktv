namespace QuackTV.Core.Playback;

/// <summary>
/// Notices a picture that has stopped while the sound goes on, from something that changes with every picture drawn
/// and the sound's position. Looked at about once a second. The Android app has the same rule.
/// </summary>
public sealed class FreezeWatch
{
    private const long LimitMs = 8000;
    private const int ArmedAfter = 5;
    private string? _picture;
    private double _sound;
    private long _at, _stillSince = -1;
    private int _moving;

    /// <summary>For another channel, or after any time in which a still picture was to be expected.</summary>
    public void Reset() => (_picture, _moving, _stillSince) = (null, 0, -1);

    /// <returns>True once, when the picture has stood still for eight seconds with the sound running.</returns>
    public bool Frozen(long nowMs, string? picture, double? sound)
    {
        if (picture is null || sound is not { } position)
        {
            Reset();
            return false;
        }
        if (_picture is null) Reset();
        else if (picture != _picture) (_moving, _stillSince) = (_moving + 1, -1);
        // Only a picture that was moving can freeze: a still or slide-show channel never gets this far.
        else if (_moving < ArmedAfter) _moving = 0;
        else if (position <= _sound) _stillSince = -1;
        else if (_stillSince < 0) _stillSince = _at;
        (_picture, _sound, _at) = (picture, position, nowMs);
        if (_stillSince < 0 || nowMs - _stillSince < LimitMs) return false;
        Reset();
        return true;
    }
}
