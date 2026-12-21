namespace CrossLab.NodeAgent.Android;

/// <param name="IsKey">Whether a decoder can start here. Key units carry their parameter sets.</param>
public readonly record struct H264AccessUnit(byte[] Data, bool IsKey);

/// <summary>
/// Cuts the byte stream of <c>screenrecord</c> into the single pictures that browser decoders need.
/// A picture ends where the next one starts, or when the stream pauses: see <see cref="Flush"/>.
/// </summary>
public sealed class H264AccessUnitReader
{
    /// <summary>More than any picture at the sizes the stream uses. Beyond this the input is not video.</summary>
    internal const int MaxUnitBytes = 8 * 1024 * 1024;

    private const int IdrSlice = 5;
    private const int SequenceParameters = 7;

    private readonly List<byte> _buffer = [];
    private int _scanned;
    private bool _hasPicture;
    private bool _isKey;

    /// <summary>Set when the stream cannot be cut reliably any more. The encoder must be restarted.</summary>
    public bool IsBroken { get; private set; }

    public IReadOnlyList<H264AccessUnit> Append(ReadOnlySpan<byte> bytes)
    {
        List<H264AccessUnit> units = [];
        if (IsBroken || bytes.IsEmpty)
        {
            return units;
        }

        // After a pause was taken for the end of a picture, only a new unit may follow.
        if (_buffer.Count == 0 && bytes[0] != 0)
        {
            IsBroken = true;
            return units;
        }

        _buffer.AddRange(bytes);
        while (FindStartCode(_scanned) is { } start && start.Header + 1 < _buffer.Count)
        {
            var type = _buffer[start.Header] & 0x1F;
            var isSlice = type is >= 1 and <= IdrSlice;

            // A slice whose first macroblock is 0 begins a picture. Its exp-Golomb code is a leading 1 bit.
            var beginsPicture = isSlice ? (_buffer[start.Header + 1] & 0x80) != 0 : type is >= 6 and <= 9;
            if (_hasPicture && beginsPicture)
            {
                units.Add(Take(start.Offset));
                _scanned = start.Header - start.Offset;
            }
            else
            {
                _scanned = start.Header;
            }

            _hasPicture |= isSlice;
            _isKey |= type is IdrSlice or SequenceParameters;
        }

        IsBroken = _buffer.Count > MaxUnitBytes;
        return units;
    }

    /// <summary>Ends the current picture. Call when no more bytes arrived for longer than one picture takes to transfer.</summary>
    public H264AccessUnit? Flush() => _hasPicture ? Take(_buffer.Count) : null;

    private H264AccessUnit Take(int length)
    {
        var unit = new H264AccessUnit([.. _buffer[..length]], _isKey);
        _buffer.RemoveRange(0, length);
        (_scanned, _hasPicture, _isKey) = (0, false, false);
        return unit;
    }

    private (int Offset, int Header)? FindStartCode(int from)
    {
        for (var i = from; i + 3 < _buffer.Count; i++)
        {
            if (_buffer[i] == 0 && _buffer[i + 1] == 0 && _buffer[i + 2] == 1)
            {
                // The optional fourth byte belongs to the start code, unless it was part of an earlier unit.
                return (i > from && _buffer[i - 1] == 0 ? i - 1 : i, i + 3);
            }
        }

        return null;
    }
}
