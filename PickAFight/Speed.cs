namespace PickAFight;

/// <summary>
/// The frame rate of this machine in each fight, for the log: before it, and while it is on. Frames of a paused game don't count.
/// </summary>
public sealed class Speed
{
    double _second, _time, _longest, _lowest, _before, _fastest;
    int _inSecond, _frames, _people;
    bool _on;
    string _title = "";

    /// <summary>One frame that took so many seconds. A line for the log when a fight has just ended, else null.</summary>
    public string? Frame(bool on, string title, int people, bool paused, double speed, double took)
    {
        string? line = null;
        // A rematch goes from one fight to the next by way of a clean-up, so each has its own line.
        if (on != _on)
        {
            if (_on && _time >= 1)
                line = FormattableString.Invariant($"fps: {_title}, {_people} people, {_time:0} s: {_frames / _time:0} on average, {(_lowest < double.MaxValue ? _lowest : _frames / _time):0} in the slowest second, longest frame {_longest * 1000:0} ms, {_before:0} before the fight, speed up to {_fastest:0.#}x");
            _on = on; _second = _time = _longest = _fastest = 0; _inSecond = _frames = _people = 0; _lowest = double.MaxValue;
        }
        if (paused || took <= 0) return line;
        if (on) { _title = title; _people = Math.Max(_people, people); _fastest = Math.Max(_fastest, speed); _time += took; _frames++; _longest = Math.Max(_longest, took); }
        _second += took; _inSecond++;
        if (_second < 1) return line;
        double rate = _inSecond / _second; _second = 0; _inSecond = 0;
        if (on) _lowest = Math.Min(_lowest, rate); else _before = rate;
        return line;
    }
}
