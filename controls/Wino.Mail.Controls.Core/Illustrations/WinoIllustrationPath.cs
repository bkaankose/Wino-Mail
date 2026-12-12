using System.Globalization;

namespace Wino.Mail.Controls.Core.Illustrations;

public enum WinoPathSegmentKind
{
    Move,
    Line,
    Cubic,
    Close,
}

/// <summary>An absolute path segment. Cubic uses both control points; Move and Line use only the end point.</summary>
public readonly record struct WinoPathSegment(WinoPathSegmentKind Kind, double X1, double Y1, double X2, double Y2, double X, double Y);

/// <summary>
/// Parses the SVG path subset the illustrations use (M L H V C Q Z, absolute and relative) into
/// absolute segments, with quadratics raised to cubics so every renderer needs only move, line,
/// cubic and close.
/// </summary>
public static class WinoIllustrationPath
{
    public static WinoPathSegment[] Parse(string data)
    {
        var segments = new List<WinoPathSegment>();
        var tokens = new Tokenizer(data);
        double x = 0, y = 0, startX = 0, startY = 0;
        char command = 'M';

        while (tokens.HasMore)
        {
            if (tokens.TryCommand(out var next))
                command = next;

            bool relative = char.IsLower(command);
            double ox = relative ? x : 0, oy = relative ? y : 0;

            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    x = ox + tokens.Number();
                    y = oy + tokens.Number();
                    startX = x;
                    startY = y;
                    segments.Add(new(WinoPathSegmentKind.Move, 0, 0, 0, 0, x, y));
                    command = relative ? 'l' : 'L';
                    break;
                case 'L':
                    x = ox + tokens.Number();
                    y = oy + tokens.Number();
                    segments.Add(new(WinoPathSegmentKind.Line, 0, 0, 0, 0, x, y));
                    break;
                case 'H':
                    x = ox + tokens.Number();
                    segments.Add(new(WinoPathSegmentKind.Line, 0, 0, 0, 0, x, y));
                    break;
                case 'V':
                    y = oy + tokens.Number();
                    segments.Add(new(WinoPathSegmentKind.Line, 0, 0, 0, 0, x, y));
                    break;
                case 'C':
                {
                    double x1 = ox + tokens.Number(), y1 = oy + tokens.Number();
                    double x2 = ox + tokens.Number(), y2 = oy + tokens.Number();
                    x = ox + tokens.Number();
                    y = oy + tokens.Number();
                    segments.Add(new(WinoPathSegmentKind.Cubic, x1, y1, x2, y2, x, y));
                    break;
                }
                case 'Q':
                {
                    double qx = ox + tokens.Number(), qy = oy + tokens.Number();
                    double ex = ox + tokens.Number(), ey = oy + tokens.Number();
                    segments.Add(new(WinoPathSegmentKind.Cubic,
                        x + (2.0 / 3.0 * (qx - x)), y + (2.0 / 3.0 * (qy - y)),
                        ex + (2.0 / 3.0 * (qx - ex)), ey + (2.0 / 3.0 * (qy - ey)),
                        ex, ey));
                    x = ex;
                    y = ey;
                    break;
                }
                case 'Z':
                    segments.Add(new(WinoPathSegmentKind.Close, 0, 0, 0, 0, startX, startY));
                    x = startX;
                    y = startY;
                    break;
                default:
                    throw new FormatException($"Unsupported path command '{command}'.");
            }
        }

        return [.. segments];
    }

    private ref struct Tokenizer(string data)
    {
        private readonly ReadOnlySpan<char> _data = data;
        private int _index;

        public bool HasMore
        {
            get
            {
                SkipSeparators();
                return _index < _data.Length;
            }
        }

        public bool TryCommand(out char command)
        {
            SkipSeparators();
            command = _index < _data.Length ? _data[_index] : '\0';
            if (!char.IsLetter(command)) return false;
            _index++;
            return true;
        }

        public double Number()
        {
            SkipSeparators();
            int start = _index;
            if (_index < _data.Length && (_data[_index] == '-' || _data[_index] == '+')) _index++;
            while (_index < _data.Length && (char.IsDigit(_data[_index]) || _data[_index] == '.')) _index++;
            return double.Parse(_data[start.._index], NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private void SkipSeparators()
        {
            while (_index < _data.Length && (_data[_index] == ' ' || _data[_index] == ',')) _index++;
        }
    }
}
