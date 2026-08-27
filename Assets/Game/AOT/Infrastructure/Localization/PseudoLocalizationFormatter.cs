using System;
using System.Text;

namespace TGF.Game.Localization
{
    /// <summary>
    /// 在保留富文本标签与格式占位符的前提下生成伪本地化文本。
    /// </summary>
    public static class PseudoLocalizationFormatter
    {
        private const string LatinLower = "abcdefghijklmnopqrstuvwxyz";
        private const string AccentedLower = "áƀçđéƒğĥíĵķľɱñóƥɋŕşŧúṽŵẋýž";
        private const string LatinUpper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        private const string AccentedUpper = "ÁɃÇĐÉƑĞĤÍĴĶĽṀÑÓƤɊŔŞŦÚṼŴẊÝŽ";

        public static string Transform(string text, PseudoLocalizationMode mode)
        {
            if (text == null)
            {
                throw new ArgumentNullException(nameof(text));
            }

            switch (mode)
            {
                case PseudoLocalizationMode.None:
                    return text;
                case PseudoLocalizationMode.AccentedExpanded:
                    return AccentAndExpand(text);
                case PseudoLocalizationMode.RightToLeft:
                    return $"\u202B{text}\u202C";
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode));
            }
        }

        private static string AccentAndExpand(string text)
        {
            var result = new StringBuilder(text.Length + Math.Max(8, text.Length / 3));
            result.Append('⟦');
            var visibleCharacters = 0;
            for (var index = 0; index < text.Length; index++)
            {
                if (TryAppendToken(text, ref index, result))
                {
                    continue;
                }

                var character = Accent(text[index]);
                result.Append(character);
                if (!char.IsWhiteSpace(character))
                {
                    visibleCharacters++;
                    if (visibleCharacters % 4 == 0)
                    {
                        result.Append('~');
                    }
                }
            }

            result.Append('⟧');
            return result.ToString();
        }

        private static bool TryAppendToken(string text, ref int index, StringBuilder output)
        {
            var start = text[index];
            var closing = start == '<' ? '>' : start == '{' ? '}' : '\0';
            if (closing != '\0')
            {
                var end = text.IndexOf(closing, index + 1);
                if (end >= 0)
                {
                    output.Append(text, index, end - index + 1);
                    index = end;
                    return true;
                }
            }

            if (start == '%' && index + 1 < text.Length && char.IsLetter(text[index + 1]))
            {
                output.Append(start);
                output.Append(text[index + 1]);
                index++;
                return true;
            }

            return false;
        }

        private static char Accent(char character)
        {
            var lowerIndex = LatinLower.IndexOf(character);
            if (lowerIndex >= 0)
            {
                return AccentedLower[lowerIndex];
            }

            var upperIndex = LatinUpper.IndexOf(character);
            return upperIndex >= 0 ? AccentedUpper[upperIndex] : character;
        }
    }
}
