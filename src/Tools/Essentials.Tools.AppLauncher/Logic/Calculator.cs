using System.Globalization;

namespace Essentials.Tools.AppLauncher;

/// <summary>Works out sums as you type. Anything that is not clearly a sum is left alone.</summary>
public static class Calculator
{
    private const int MaxLength = 200;

    public static bool TryEvaluate(string text, CultureInfo culture, out string answer)
    {
        answer = "";
        text = text.Trim().Trim('=').Trim();
        if (text.Length is 0 or > MaxLength || !text.Any(char.IsAsciiDigit)) return false;

        var parser = new Parser(text.ToLowerInvariant(), culture.NumberFormat);
        if (parser.Run() is not { } value || !double.IsFinite(value)) return false;
        answer = Format(value, culture);
        return true;
    }

    private static string Format(double value, CultureInfo culture)
    {
        var size = Math.Abs(value);
        // Converting to decimal rounds to 15 digits, which turns 0.30000000000000004 back into 0.3.
        return size is 0 or >= 1e-9 and < 1e15
            ? ((decimal)value).ToString("#,##0.###############", culture)
            : value.ToString("G12", culture);
    }

    private sealed class Parser(string text, NumberFormatInfo format)
    {
        private readonly char _decimal = format.NumberDecimalSeparator[0];
        private int _at;
        private bool _isSum;
        private bool _failed;
        private bool _percent;

        public double? Run()
        {
            var value = Sum();
            SkipSpaces();
            return _failed || !_isSum || _at < text.Length ? null : value;
        }

        private double Sum()
        {
            var left = Product();
            while (!_failed)
            {
                var plus = Take('+');
                if (!plus && !Take('-') && !Take('−')) return left;
                _isSum = true;
                var right = Product();
                // As on a pocket calculator, 200 + 10% is 220.
                if (_percent) right *= left;
                left = plus ? left + right : left - right;
                _percent = false;
            }
            return left;
        }

        private double Product()
        {
            var left = Signed();
            while (!_failed)
            {
                Func<double, double, double> apply;
                if (Take('*') || Take('×')) apply = (a, b) => a * b;
                else if (Take('/') || Take('÷')) apply = (a, b) => a / b;
                else if (TakeWord("mod")) apply = (a, b) => a % b;
                else if (TakeWord("of")) apply = (a, b) => a * b;
                else if (Peek() is '(' or >= 'a' and <= 'z') apply = (a, b) => a * b;
                else return left;
                _isSum = true;
                left = apply(left, Signed());
                _percent = false;
            }
            return left;
        }

        private double Signed()
        {
            var negative = false;
            while (true)
            {
                if (Take('-') || Take('−')) negative = !negative;
                else if (!Take('+')) break;
            }
            var value = Power();
            return negative ? -value : value;
        }

        private double Power()
        {
            var value = Atom();
            _percent = false;
            if (Take('%'))
            {
                _isSum = _percent = true;
                value /= 100;
            }
            if (!Take('^')) return value;
            _isSum = true;
            var result = Math.Pow(value, Signed());
            _percent = false;
            return result;
        }

        private double Atom()
        {
            if (_failed) return 0;
            if (Take('('))
            {
                var value = Sum();
                if (!Take(')')) _failed = true;
                return value;
            }
            if (TakeWord("pi")) return Math.PI;
            if (TakeWord("e")) return Math.E;
            foreach (var (name, function) in Functions)
            {
                if (!TakeWord(name)) continue;
                if (Peek() != '(') break;
                _isSum = true;
                return function(Atom());
            }
            return Number();
        }

        private static readonly (string, Func<double, double>)[] Functions =
        [
            ("sqrt", Math.Sqrt), ("abs", Math.Abs), ("round", v => Math.Round(v, MidpointRounding.AwayFromZero)),
            ("floor", Math.Floor), ("ceil", Math.Ceiling), ("sin", Math.Sin), ("cos", Math.Cos), ("tan", Math.Tan),
            ("log", Math.Log10), ("ln", Math.Log),
        ];

        private double Number()
        {
            SkipSpaces();
            var digits = new System.Text.StringBuilder();
            var seenPoint = false;
            while (_at < text.Length)
            {
                var c = text[_at];
                if (char.IsAsciiDigit(c)) digits.Append(c);
                else if (c == _decimal && !seenPoint) { digits.Append('.'); seenPoint = true; }
                else if (c is ',' or '.' && !seenPoint && digits.Length > 0 && IsGroup(_at + 1)) { }
                else if (c == 'e' && digits.Length > 0 && Exponent() is { } exponent) { digits.Append(exponent); break; }
                else break;
                _at++;
            }
            if (double.TryParse(digits.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return value;
            _failed = true;
            return 0;
        }

        private bool IsGroup(int start) =>
            start + 3 <= text.Length && text.AsSpan(start, 3).IndexOfAnyExceptInRange('0', '9') < 0
            && (start + 3 == text.Length || !char.IsAsciiDigit(text[start + 3]));

        private string? Exponent()
        {
            var end = _at + 1;
            if (end < text.Length && text[end] is '+' or '-') end++;
            var firstDigit = end;
            while (end < text.Length && char.IsAsciiDigit(text[end])) end++;
            if (end == firstDigit) return null;
            var exponent = text[_at..end];
            _at = end;
            return exponent;
        }

        private void SkipSpaces()
        {
            while (_at < text.Length && char.IsWhiteSpace(text[_at])) _at++;
        }

        private char Peek()
        {
            SkipSpaces();
            return _at < text.Length ? text[_at] : '\0';
        }

        private bool Take(char symbol)
        {
            if (Peek() != symbol) return false;
            _at++;
            return true;
        }

        private bool TakeWord(string word)
        {
            SkipSpaces();
            var end = _at + word.Length;
            if (string.CompareOrdinal(text, _at, word, 0, word.Length) != 0) return false;
            if (end < text.Length && char.IsAsciiLetter(text[end])) return false;
            _at = end;
            return true;
        }
    }
}
