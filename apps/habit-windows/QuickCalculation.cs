using System.Globalization;

namespace ProPig.Habits;

// Decimal arithmetic only. A typed expression is never converted to a shell or script command.
internal static class QuickCalculation
{
    internal const int Limit = 128;
    internal static bool Evaluate(string text, out string result, out string message)
    {
        result = message = "";
        if (string.IsNullOrWhiteSpace(text)) { message = "계산할 식을 입력하세요."; return false; }
        if (text.Length > Limit) { message = "식은 128자까지 입력할 수 있어요."; return false; }
        try
        {
            var value = new Parser(text).Read();
            result = value.ToString("0.############################", CultureInfo.InvariantCulture);
            return true;
        }
        catch (DivideByZeroException) { message = "0으로 나눌 수 없어요."; }
        catch (OverflowException) { message = "계산할 수 있는 숫자 범위를 넘었어요."; }
        catch (FormatException) { message = "숫자, 괄호와 사칙연산 기호를 확인해 주세요."; }
        return false;
    }

    private sealed class Parser(string text)
    {
        private int position;
        private char Next
        {
            get { while (position < text.Length && char.IsWhiteSpace(text[position])) position++; return position < text.Length ? text[position] : '\0'; }
        }
        internal decimal Read()
        {
            var value = Sum(0);
            if (Next != '\0' || position != text.Length) throw new FormatException();
            return value;
        }
        private decimal Sum(int depth)
        {
            var value = Product(depth);
            while (Next is '+' or '-' or '−')
            {
                var op = text[position++];
                var right = Product(depth);
                value = op == '+' ? value + right : value - right;
            }
            return value;
        }
        private decimal Product(int depth)
        {
            var value = Operand(depth);
            while (Next is '*' or '×' or '/' or '÷')
            {
                var op = text[position++];
                var right = Operand(depth);
                value = op is '*' or '×' ? value * right : value / right;
            }
            return value;
        }
        private decimal Operand(int depth)
        {
            if (depth > 20) throw new FormatException();
            var token = Next;
            if (token is '+' or '-' or '−')
            {
                position++;
                var signed = Operand(depth+1);
                return token == '+' ? signed : -signed;
            }
            if (token == '(')
            {
                position++;
                var value = Sum(depth+1);
                if (Next != ')') throw new FormatException();
                position++;
                return value;
            }
            var start = position;
            while (position < text.Length && (char.IsAsciiDigit(text[position]) || text[position]=='.')) position++;
            if (position==start || !decimal.TryParse(text.AsSpan(start,position-start),NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture,out var number)) throw new FormatException();
            return number;
        }
    }
}
