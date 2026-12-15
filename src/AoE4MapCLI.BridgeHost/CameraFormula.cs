using System;
using System.Collections.Generic;
using System.Globalization;

namespace AoE4MapCLI.BridgeHost
{
    // A bounded expression grammar, with no access to processes, files or CLR members.
    internal sealed class CameraFormula
    {
        internal delegate double Expression(double t, double u);
        private readonly string text;
        private int offset, depth;

        private CameraFormula(string text) { this.text = text; }

        internal static Expression Parse(string text)
        {
            if (String.IsNullOrWhiteSpace(text) || text.Length > 512)
                throw new ArgumentException("A camera expression needs 1..512 characters.");
            var parser = new CameraFormula(text);
            var result = parser.Comparison();
            parser.Peek();
            if (parser.offset != text.Length) throw parser.Error("Unexpected character");
            return result;
        }

        private Expression Comparison()
        {
            Expression left = Sum();
            foreach (string op in new[] { "<=", ">=", "==", "!=", "<", ">" })
            {
                if (!Take(op)) continue;
                Expression right = Sum();
                return (t, u) => Compare(op, left(t, u), right(t, u)) ? 1 : 0;
            }
            return left;
        }

        private static bool Compare(string op, double a, double b)
        {
            Finite(a); Finite(b);
            switch (op)
            {
                case "<=": return a <= b;
                case ">=": return a >= b;
                case "==": return a == b;
                case "!=": return a != b;
                case "<": return a < b;
                default: return a > b;
            }
        }

        private Expression Sum()
        {
            Expression left = Product();
            while (Peek() == '+' || Peek() == '-')
            {
                char op = text[offset++];
                Expression a = left, b = Product();
                left = op == '+' ? (Expression)((t, u) => a(t, u) + b(t, u)) : (t, u) => a(t, u) - b(t, u);
            }
            return left;
        }

        private Expression Product()
        {
            Expression left = Unary();
            while (Peek() == '*' || Peek() == '/' || Peek() == '%')
            {
                char op = text[offset++];
                Expression a = left, b = Unary();
                left = (t, u) => op == '*' ? a(t, u) * b(t, u) : op == '/' ? a(t, u) / b(t, u) : a(t, u) % b(t, u);
            }
            return left;
        }

        private Expression Unary()
        {
            if (++depth > 32) throw Error("Expression nesting exceeds 32 levels");
            try
            {
                if (Take("+")) return Unary();
                if (Take("-")) { Expression negative = Unary(); return (t, u) => -negative(t, u); }
                Expression left = Atom();
                if (!Take("^")) return left;
                Expression right = Unary();
                return (t, u) => Math.Pow(left(t, u), right(t, u));
            }
            finally { depth--; }
        }

        private Expression Atom()
        {
            if (Take("(")) { var expression = Comparison(); Require(")"); return expression; }
            char first = Peek();
            int start = offset;
            if (Char.IsDigit(first) || first == '.')
            {
                while (Char.IsDigit(PeekRaw()) || PeekRaw() == '.') offset++;
                if (PeekRaw() == 'e' || PeekRaw() == 'E')
                {
                    offset++;
                    if (PeekRaw() == '+' || PeekRaw() == '-') offset++;
                    while (Char.IsDigit(PeekRaw())) offset++;
                }
                if (!Double.TryParse(text.Substring(start, offset - start), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                    throw Error("Invalid number");
                Finite(value);
                return (t, u) => value;
            }
            if (!Char.IsLetter(first)) throw Error("Expected number, variable or function");
            while (Char.IsLetterOrDigit(PeekRaw()) || PeekRaw() == '_') offset++;
            string name = text.Substring(start, offset - start);
            if (!Take("("))
            {
                switch (name)
                {
                    case "t": return (t, u) => t;
                    case "u": return (t, u) => u;
                    case "pi": return (t, u) => Math.PI;
                    case "e": return (t, u) => Math.E;
                    default: throw Error("Unknown variable " + name);
                }
            }
            var args = new List<Expression>();
            do { args.Add(Comparison()); } while (Take(","));
            Require(")");
            Expression One(Func<double, double> f) => args.Count == 1 ? (Expression)((t, u) => f(Finite(args[0](t, u)))) : throw Error("Expected one argument to " + name);
            Expression Two(Func<double, double, double> f) => args.Count == 2 ? (Expression)((t, u) => f(Finite(args[0](t, u)), Finite(args[1](t, u)))) : throw Error("Expected two arguments to " + name);
            switch (name)
            {
                case "sin": return One(Math.Sin);
                case "cos": return One(Math.Cos);
                case "tan": return One(Math.Tan);
                case "asin": return One(Math.Asin);
                case "acos": return One(Math.Acos);
                case "atan": return One(Math.Atan);
                case "atan2": return Two(Math.Atan2);
                case "sqrt": return One(Math.Sqrt);
                case "abs": return One(Math.Abs);
                case "exp": return One(Math.Exp);
                case "log": return One(Math.Log);
                case "floor": return One(Math.Floor);
                case "ceil": return One(Math.Ceiling);
                case "min": return Two(Math.Min);
                case "max": return Two(Math.Max);
                case "pow": return Two(Math.Pow);
                case "if" when args.Count == 3:
                    return (t, u) => Finite(args[0](t, u)) != 0 ? args[1](t, u) : args[2](t, u);
                default: throw Error("Unknown function or wrong argument count: " + name);
            }
        }

        private static double Finite(double value) => Double.IsNaN(value) || Double.IsInfinity(value)
            ? throw new ArgumentException("Camera expression produced a non-finite value.") : value;
        private char PeekRaw() => offset < text.Length ? text[offset] : '\0';
        private char Peek() { while (Char.IsWhiteSpace(PeekRaw())) offset++; return PeekRaw(); }
        private bool Take(string token)
        {
            Peek();
            if (text.Length - offset < token.Length || String.CompareOrdinal(text, offset, token, 0, token.Length) != 0) return false;
            offset += token.Length;
            return true;
        }
        private void Require(string token) { if (!Take(token)) throw Error("Expected " + token); }
        private ArgumentException Error(string reason) => new ArgumentException($"{reason} at expression character {offset + 1}.");
    }
}
