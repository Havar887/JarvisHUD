using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace JarvisHUD;

internal static class DailyTools
{
    private static readonly CultureInfo Russian = CultureInfo.GetCultureInfo("ru-RU");
    private static readonly Dictionary<string, int> Numbers = new()
    {
        ["ноль"] = 0, ["один"] = 1, ["одна"] = 1, ["одну"] = 1, ["два"] = 2, ["две"] = 2,
        ["три"] = 3, ["четыре"] = 4, ["пять"] = 5, ["шесть"] = 6, ["семь"] = 7, ["восемь"] = 8, ["девять"] = 9,
        ["десять"] = 10, ["одиннадцать"] = 11, ["двенадцать"] = 12, ["тринадцать"] = 13, ["четырнадцать"] = 14,
        ["пятнадцать"] = 15, ["шестнадцать"] = 16, ["семнадцать"] = 17, ["восемнадцать"] = 18, ["девятнадцать"] = 19,
        ["двадцать"] = 20, ["тридцать"] = 30, ["сорок"] = 40, ["пятьдесят"] = 50, ["пятидесяти"] = 50,
        ["шестьдесят"] = 60, ["семьдесят"] = 70, ["восемьдесят"] = 80, ["девяносто"] = 90,
        ["сто"] = 100, ["двести"] = 200, ["триста"] = 300, ["четыреста"] = 400, ["пятьсот"] = 500,
        ["шестьсот"] = 600, ["семьсот"] = 700, ["восемьсот"] = 800, ["восьмисот"] = 800, ["девятьсот"] = 900,
        ["тысяча"] = 1000, ["тысячи"] = 1000, ["тысяч"] = 1000
    };
    private static readonly string Numeral = $@"\b(?:{string.Join("|", Numbers.Keys)})\b";
    private static readonly Regex NumberWords = new($@"{Numeral}(?: +{Numeral})*");
    private static readonly Regex TimerRequest = new(@"^(?:поставь|запусти|установи) таймер(?: на)?(?: (?<duration>.*))?$");
    private static readonly Regex TimerUnit = new(@"(?<number>[0-9]{1,5}) *(?<unit>час(?:а|ов)?|минут(?:а|у|ы)?|секунд(?:а|у|ы)?)\b");
    private const string CalculationCommand = "посчитай|вычисли|высчитай|рассчитай";
    private static readonly Regex CalculationPrefix = new($@"^(?:{CalculationCommand}|сколько(?: будет)?|чему равно)\b[ :–—]*");
    private static readonly Regex SpokenOperator = new(@"\b(?:умножить|умножь|умноженное) +на\b|[×·✕]|(?<=[0-9]) *[xх] *(?=[0-9])");
    private const string SignedNumber = @"-?[0-9]+(?:[.,][0-9]+)?";
    private static readonly Regex PowerExpression = new(
        $@"^(?:(?<base>{SignedNumber})|\( *(?<base>{SignedNumber}) *\)) *(?:(?:в +)?(?<word>квадрате?|кубе?)|(?<symbol>\^ *[23]|[²³]))$");
    private static readonly Regex ProposedResult = new(
        $@"^(?:нет[ ,.]+(?:это +)?|(?:правильный )?ответ[ :–—]+)(?<number>{SignedNumber})$");

    public static string? ClockReply(string request, DateTimeOffset now) => request switch
    {
        // Whisper sometimes transcribes «который» as «которые» in this short question.
        "который час" or "который сейчас час" or "которые сейчас час" or
        "сколько времени" or "какое сейчас время" or "время" =>
            $"Сейчас {now:HH:mm}.",
        "какое сегодня число" or "какая сегодня дата" or "какой сегодня день" or "сегодняшняя дата" =>
            $"Сегодня {now.ToString("dddd, d MMMM yyyy года", Russian)}.",
        _ => null
    };

    public static bool TryTimer(string request, out TimeSpan duration)
    {
        duration = default;
        var match = TimerRequest.Match(request);
        if (!match.Success)
            return false;

        string text = Digits(match.Groups["duration"].Value);
        if (text is "минуту" or "час" or "секунду")
            text = "1 " + text;

        int end = 0;
        int seconds = 0;
        var units = TimerUnit.Matches(text);
        foreach (Match unit in units)
        {
            if (text[end..unit.Index].Trim(' ', ',') is not ("" or "и"))
                return true;
            end = unit.Index + unit.Length;
            int amount = int.Parse(unit.Groups["number"].Value, CultureInfo.InvariantCulture);
            seconds += amount * (unit.Groups["unit"].Value[0] switch { 'ч' => 3600, 'м' => 60, _ => 1 });
            if (seconds > 86400)
                return true;
        }
        if (end != text.Length || seconds == 0)
            return true;

        duration = TimeSpan.FromSeconds(seconds);
        return true;
    }

    public static string? Calculate(string request) => Calculate(request, out _);

    public static decimal? ReadProposedResult(string request)
    {
        var match = ProposedResult.Match(Digits(request));
        return match.Success && decimal.TryParse(match.Groups["number"].Value.Replace(',', '.'),
            NumberStyles.Float, CultureInfo.InvariantCulture, out decimal result) ? result : null;
    }

    public static string? CheckCalculation(string previousRequest, decimal proposedResult)
    {
        Calculate(previousRequest, out string? result);
        if (!decimal.TryParse(result, NumberStyles.Float, Russian, out decimal actual))
            return null;

        return actual == proposedResult ? $"Перепроверил. Верно, результат — {result}."
            : $"Перепроверил. Результат — {result}.";
    }

    private static string? Calculate(string request, out string? result)
    {
        result = null;
        bool explicitCalculation = Regex.IsMatch(request, $@"^(?:{CalculationCommand})\b");
        bool howMuch = Regex.IsMatch(request, @"^сколько(?: |$)");
        string expression = CalculationPrefix.Replace(request, "");
        expression = Digits(expression);
        expression = Regex.Replace(expression, @"^(?:посчитаю|высчитаю) +(?=[0-9])", "");
        expression = SpokenOperator.Replace(expression, "*");
        expression = Regex.Replace(expression, @"\b(?:разделить|раздели|поделить|подели) +на\b|[÷:]", "/");
        expression = Regex.Replace(expression, @"\bплюс\b", "+");
        expression = Regex.Replace(expression, @"\bминус\b|[−–]", "-");
        expression = Regex.Replace(expression, @"(?<![0-9)])([+-]) +(?=[0-9])", "$1");
        // Whisper may place a sentence break after the first number during a pause.
        expression = Regex.Replace(expression, @"(?<=[0-9)])(?:[?!…]+|[.,]\s+)\s*(?=[+*/-])", " ");
        expression = Regex.Replace(expression, @"\bпроцент(?:а|ов|ы)?\b", "%");
        expression = Regex.Replace(expression, @"% *\bот\b", "% *");
        expression = Regex.Replace(expression, @"([0-9]+(?:[.,][0-9]+)?) *%", "($1 / 100)");
        var power = PowerExpression.Match(expression);
        if (power.Success)
        {
            try
            {
                decimal number = decimal.Parse(power.Groups["base"].Value.Replace(',', '.'),
                    NumberStyles.Float, CultureInfo.InvariantCulture);
                string symbol = power.Groups["symbol"].Value;
                bool cube = power.Groups["word"].Value.StartsWith("куб", StringComparison.Ordinal)
                    || symbol.EndsWith('3') || symbol == "³";
                decimal value = cube ? number * number * number : number * number;
                if (symbol.Length > 0 && !cube && expression.StartsWith('-'))
                    value = -value;
                result = value.ToString("G29", Russian);
                return $"Результат — {result}.";
            }
            catch (OverflowException)
            {
                return "Результат слишком большой для калькулятора.";
            }
        }

        bool arithmetic = Regex.IsMatch(expression, @"^[0-9.,+*/() -]+$") && expression.Any(char.IsAsciiDigit);
        const string invalid = "Укажите выражение, например «посчитай семнадцать процентов от восьмисот пятидесяти».";
        if (request.StartsWith("сколько будет ", StringComparison.Ordinal) &&
            Regex.IsMatch(expression, @"^[0-9]+ +(?:[а-я]+ +)?на +[0-9]+$"))
            return "Уточните действие между числами. Например, скажите «умножь семь на девяносто».";
        if (!arithmetic || (!explicitCalculation && !howMuch && !expression.Any(x => "+-*/".Contains(x))))
            return explicitCalculation ? invalid : null;
        if (expression.Length > 180)
            return "Выражение слишком длинное.";

        try
        {
            using var table = new DataTable { Locale = CultureInfo.InvariantCulture };
            object value = table.Compute(expression.Replace(',', '.'), "");
            double number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
            if (!double.IsFinite(number))
                return "Делить на ноль нельзя.";
            result = number.ToString("G12", Russian);
            return $"Результат — {result}.";
        }
        catch (Exception ex) when (ex is DataException or ArithmeticException or FormatException)
        {
            return "Не удалось вычислить выражение. Проверьте делители и скобки.";
        }
    }

    private static string Digits(string text) => NumberWords.Replace(text, match =>
    {
        int total = 0;
        int group = 0;
        foreach (string word in match.Value.Split(' '))
        {
            int value = Numbers[word];
            if (value == 1000)
            {
                total += Math.Max(1, group) * value;
                group = 0;
            }
            else
                group += value;
        }
        return (total + group).ToString(CultureInfo.InvariantCulture);
    });
}
