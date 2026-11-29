using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace JarvisHUD;

internal static class RussianSpeechText
{
    private static readonly Regex Number = new(@"(?<number>[0-9]+(?<fraction>[.,][0-9]+)?)(?<percent>[ \u00A0\u202F]*%)?");
    private static readonly Regex AsterisksBetweenDigits = new(@"(?<=[0-9])\*+(?=[0-9])");
    private static readonly Regex Operator = new(@"(?<=[0-9])\s*[+×÷/=]\s*(?=[−-]?[0-9])|(?<=[0-9])\s*[-−]\s*(?=[0-9])|(?<![\p{L}\p{N}])[-−](?=[0-9])");
    private static readonly Dictionary<string, string> Pronunciations = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Windows"] = "виндоус", ["Unity"] = "юнити", ["Linux"] = "линукс",
        ["GitHub"] = "гитхаб", ["Git"] = "гит", ["Rider"] = "райдер",
        ["API"] = "эй пи ай", ["CPU"] = "си пи ю", ["GPU"] = "джи пи ю",
        ["Ollama"] = "оллама", ["Whisper"] = "уиспер", ["Silero"] = "силеро",
        ["C#"] = "си шарп", ["C++"] = "си плюс плюс", [".NET"] = "дот нэт",
        ["Python"] = "пайтон", ["JavaScript"] = "джаваскрипт", ["Docker"] = "докер",
        ["Firefox"] = "файрфокс", ["Zen"] = "дзен"
    };
    private static readonly Regex SpokenNames = new(
        @"(?<![\w+#])(?:" + string.Join("|", Pronunciations.Keys.OrderByDescending(name => name.Length)
            .Select(Regex.Escape)) + @")(?![\p{L}_+#])",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly string[] Units = ["ноль", "один", "два", "три", "четыре", "пять", "шесть", "семь", "восемь", "девять"];
    private static readonly string[] Teens = ["десять", "одиннадцать", "двенадцать", "тринадцать", "четырнадцать", "пятнадцать", "шестнадцать", "семнадцать", "восемнадцать", "девятнадцать"];
    private static readonly string[] Tens = ["", "", "двадцать", "тридцать", "сорок", "пятьдесят", "шестьдесят", "семьдесят", "восемьдесят", "девяносто"];
    private static readonly string[] Hundreds = ["", "сто", "двести", "триста", "четыреста", "пятьсот", "шестьсот", "семьсот", "восемьсот", "девятьсот"];
    private static readonly string[][] Scales =
    [
        [], ["тысяча", "тысячи", "тысяч"], ["миллион", "миллиона", "миллионов"],
        ["миллиард", "миллиарда", "миллиардов"], ["триллион", "триллиона", "триллионов"],
        ["квадриллион", "квадриллиона", "квадриллионов"]
    ];

    public static string Normalize(string text)
    {
        text = text.Replace("J.A.R.V.I.S.", "Джарвис").ReplaceLineEndings(" ");
        text = AsterisksBetweenDigits.Replace(text.Replace(@"\*", "*"), " ").Replace("*", "");
        text = SpokenNames.Replace(text, match =>
        {
            int end = match.Index + match.Length;
            return Pronunciations[match.Value] + (end < text.Length && char.IsAsciiDigit(text[end]) ? " " : "");
        });
        text = Operator.Replace(text, match => match.Value.Trim() switch
        {
            "+" => " плюс ",
            "×" => " умножить на ",
            "÷" or "/" => " разделить на ",
            "=" => " равно ",
            _ => " минус "
        });
        return Number.Replace(text, ReadNumber)
            .Replace("%", " процентов ").Replace("\"", "").Replace("'", "");
    }

    private static string ReadNumber(Match match)
    {
        string number = match.Groups["number"].Value;
        string fraction = match.Groups["fraction"].Value;
        string integer = number[..(number.Length - fraction.Length)];
        string spoken = ReadInteger(integer);

        // Read the fractional digits individually to preserve zeros and precision.
        if (fraction is ",5" or ".5" && integer != "0" && !match.Groups["percent"].Success)
            spoken += " с половиной";
        else if (fraction.Length > 0)
            spoken += $" запятая {ReadDigits(fraction[1..])}";
        if (!match.Groups["percent"].Success)
            return spoken;

        int lastTwo = int.Parse(integer.AsSpan(Math.Max(0, integer.Length - 2)), CultureInfo.InvariantCulture);
        return spoken + (fraction.Length > 0 ? " процента" :
            WordForm(lastTwo) switch { 0 => " процент", 1 => " процента", _ => " процентов" });
    }

    private static string ReadDigits(string text) => string.Join(" ", text.Select(digit => Units[digit - '0']));

    private static string ReadInteger(string text)
    {
        if (text.Length == 1)
            return Units[text[0] - '0'];
        if (text[0] == '0' || !long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long number))
            return ReadDigits(text);

        var groups = new Stack<string>();
        for (int scale = 0; number > 0; scale++, number /= 1000)
        {
            int group = (int)(number % 1000);
            if (group == 0)
                continue;

            int lastTwo = group % 100;
            int unit = group % 10;
            var words = new List<string>(4);
            if (group >= 100)
                words.Add(Hundreds[group / 100]);
            if (lastTwo is >= 10 and < 20)
                words.Add(Teens[unit]);
            else
            {
                if (lastTwo >= 20)
                    words.Add(Tens[lastTwo / 10]);
                if (unit != 0)
                    words.Add((scale, unit) switch { (1, 1) => "одна", (1, 2) => "две", _ => Units[unit] });
            }
            if (scale > 0)
            {
                words.Add(Scales[scale][WordForm(lastTwo)]);
            }
            groups.Push(string.Join(" ", words));
        }
        return string.Join(" ", groups);
    }

    private static int WordForm(int lastTwo) => lastTwo is >= 11 and <= 14 ? 2 :
        (lastTwo % 10) switch { 1 => 0, >= 2 and <= 4 => 1, _ => 2 };
}
