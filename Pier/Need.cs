namespace Pier;

/// <summary>
/// Tells whether a value matters just now. It must reach the upper mark for a few looks in a row, and then matters until it has been below the
/// lower mark for a few: a symbol in the top bar must not come and go with every small change, because the others beside it move.
/// </summary>
internal sealed class Need
{
    private readonly double _from, _until; private readonly int _start, _rest; private int _looks;
    public bool On { get; private set; }
    public Need(double from, double until, int start, int rest) { _from = from; _until = until; _start = start; _rest = rest; }
    public bool Look(double value)
    {
        if (On ? value < _until : value >= _from) _looks++; else _looks = 0;
        if (_looks >= (On ? _rest : _start)) { On = !On; _looks = 0; }
        return On;
    }
}
