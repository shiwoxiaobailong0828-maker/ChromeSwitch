namespace ChromeSwitch.UI.Input;

internal enum SlideChoice { None, A, B, Private, Expand }

internal sealed class SlideSelector(double distance, long dwell)
{
    private long _since;
    private SlideChoice _candidate;
    internal SlideChoice Candidate => _candidate;

    internal SlideChoice Sample(double x, double y, long elapsed)
    {
        var next = SlideChoice.None;
        if (Math.Abs(x) >= distance && Math.Abs(x) > 1.3 * Math.Abs(y))
            next = x < 0 ? SlideChoice.A : SlideChoice.B;
        else if (y >= distance && y > 1.3 * Math.Abs(x)) next = SlideChoice.Private;

        if (next != _candidate)
        {
            _candidate = next;
            _since = elapsed;
        }
        if (next == SlideChoice.None)
            return elapsed >= 1100 && Math.Max(Math.Abs(x), Math.Abs(y)) < 14
                ? SlideChoice.Expand : SlideChoice.None;
        return elapsed - _since >= dwell ? next : SlideChoice.None;
    }
}
