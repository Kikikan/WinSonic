namespace WinSonic.ViewModels;

/// <summary>
/// Turns seek bar input into seeks: exactly one per click, drag or burst of key presses. Every seek makes the
/// player reopen the stream at the new place, so a second seek to the same spot replays the moment in between
/// (a singer seems to stutter), and many seeks in a row can make the stream fail.
/// </summary>
/// <remarks>
/// Clicking the bar's track moves its value before the bar sees the pointer press, so a value change alone
/// can't tell a click from a key press. Changes are therefore held back: a press turns them into one seek on
/// release; otherwise (keys) <see cref="Flush"/> seeks once they stop coming.
/// </remarks>
public sealed class SeekGesture
{
    private bool _pressed;
    private double? _pending;

    /// <summary>Seek to this many seconds.</summary>
    public event Action<double>? Seek;

    /// <summary>While true, the bar shows where the user is going, not where the song is.</summary>
    public bool IsActive => _pressed || _pending != null;

    /// <summary>The user moved the bar (by pointer or key).</summary>
    public void ValueChanged(double seconds) => _pending = seconds;

    public void PointerPressed() => _pressed = true;

    /// <summary>The pointer was released, or the bar lost it. Seeks once, to where the bar ended up.</summary>
    public void PointerReleased(double seconds)
    {
        if (!_pressed)
        {
            return;
        }
        _pressed = false;
        _pending = null;
        Seek?.Invoke(seconds);
    }

    /// <summary>Call a moment after the last <see cref="ValueChanged"/>: seeks for key presses.</summary>
    public void Flush()
    {
        if (_pressed || _pending is not double seconds)
        {
            return;
        }
        _pending = null;
        Seek?.Invoke(seconds);
    }
}
