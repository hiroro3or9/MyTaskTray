using System.Text;
using System.Text.RegularExpressions;

namespace MyTaskTray.Services;

// 互換正規化は半角カナだけに限定し、丸数字や単位記号はそのまま残す。
internal static class JapaneseText
{
    private static readonly Dictionary<char, string> Half = BuildHalf();

    private static Dictionary<char, string> BuildHalf()
    {
        Dictionary<char, string> table = [];
        for (char c = '｡'; c <= 'ﾟ'; c++)
        {
            foreach (string suffix in new[] { "", "ﾞ", "ﾟ" })
            {
                string half = c + suffix;
                string wide = half.Normalize(NormalizationForm.FormKC);
                if (wide.Length == 1) table[wide[0]] = half;
            }
        }
        table['゛'] = "ﾞ";
        table['゜'] = "ﾟ";
        return table;
    }

    private static string ExpandKana(string text) => Regex.Replace(text, "[｡-ﾟ]+",
        m => m.Value.Normalize(NormalizationForm.FormKC), RegexOptions.None, TimeSpan.FromMilliseconds(200));

    public static string Wide(string text)
    {
        char[] chars = ExpandKana(text).ToCharArray();
        for (int i = 0; i < chars.Length; i++)
            chars[i] = chars[i] switch
            {
                ' ' => '　',
                >= '!' and <= '~' => (char)(chars[i] + 0xFEE0),
                _ => chars[i]
            };
        return new(chars);
    }

    public static string Narrow(string text)
    {
        StringBuilder result = new();
        foreach (char c in text)
        {
            if (c == '　') result.Append(' ');
            else if (c is >= '！' and <= '～') result.Append((char)(c - 0xFEE0));
            else if (Half.TryGetValue(c, out string? half)) result.Append(half);
            else result.Append(c);
        }
        return result.ToString();
    }

    public static string Kana(string text, bool hiragana)
    {
        char[] chars = ExpandKana(text).ToCharArray();
        for (int i = 0; i < chars.Length; i++)
        {
            char c = chars[i];
            if (hiragana && c is >= 'ァ' and <= 'ヶ' or 'ヽ' or 'ヾ') chars[i] = (char)(c - 0x60);
            if (!hiragana && c is >= 'ぁ' and <= 'ゖ' or 'ゝ' or 'ゞ') chars[i] = (char)(c + 0x60);
        }
        return new(chars);
    }
}
