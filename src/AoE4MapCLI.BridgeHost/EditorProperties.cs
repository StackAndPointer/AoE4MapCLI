using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace AoE4MapCLI.BridgeHost
{
    internal sealed partial class EditPlan
    {
        internal static string Text(IDictionary<string, object> data, string key, int length = 128)
        {
            if (!data.TryGetValue(key, out var v) || !(v is string text) || !IsEntityText(text, length))
                throw new ArgumentException("Invalid or missing " + key);
            return text;
        }

        private static float Number(IDictionary<string, object> data, string key, float min = -1000000, float max = 1000000)
        {
            if (!data.TryGetValue(key, out var v) || !TryCoordinate(v, out float f) || f < min || f > max)
                throw new ArgumentException("Invalid or missing " + key);
            return f;
        }

        private static void Fields(IDictionary<string, object> data, params string[] allowed)
        {
            foreach (string key in data.Keys)
                if (!allowed.Contains(key) && key != "op") throw new ArgumentException("Unexpected field: " + key);
        }

        private static IDictionary<string, object> Properties(IDictionary<string, object> data, bool optional = false)
        {
            if (!data.TryGetValue("properties", out var props) && optional) return new Dictionary<string, object>();
            if (!(props is IDictionary<string, object> values) || values.Count == 0 || values.Count > 48)
                throw new ArgumentException("Expected 1..48 properties.");
            foreach (var item in values)
                if (!IsEntityText(item.Key, 64) || !(item.Value is bool || item.Value is string text && text.Length <= 2048 &&
                    !text.Any(ch => Char.IsControl(ch) && ch != '\n' && ch != '\r') || TryCoordinate(item.Value, out _)))
                    throw new ArgumentException("Invalid property or value: " + item.Key);
            return values;
        }
    }

    internal sealed partial class ScenarioCommands
    {
        private static object PropertyValue(object value)
        {
            if (value == null) return null;
            if (value.GetType().IsEnum) return value.ToString();
            if (value.GetType().Name == "ColourProxy") return HexColour(value);
            return value;
        }

        private static Dictionary<string, object> ReadFields(object target, string fields)
        {
            var result = new Dictionary<string, object>();
            foreach (string name in fields.Split(' '))
            {
                var prop = target.GetType().GetProperty(name);
                if (prop != null) result.Add(name, PropertyValue(prop.GetValue(target)));
            }
            return result;
        }

        // All exposed native members are explicitly allowlisted; never accept arbitrary reflection paths.
        private Dictionary<string, object> BindFields(Type type, string fields, IDictionary<string, object> input)
        {
            var result = new Dictionary<string, object>();
            foreach (var entry in input)
            {
                var key = entry.Key;
                var prop = fields.Split(' ').Contains(key) ? type.GetProperty(key) : null;
                if (prop?.GetSetMethod() == null) throw new ArgumentException($"Unsupported {type.Name} property: {key}");
                Type t = prop.PropertyType;
                object value = entry.Value;
                if (t.IsEnum && value is string label && Enum.GetNames(t).Contains(label)) value = Enum.Parse(t, label);
                else if (t.Name == "ColourProxy" && value is string rgb && System.Text.RegularExpressions.Regex.IsMatch(rgb, @"\A#[0-9a-fA-F]{6}\z"))
                    value = ColourValue(rgb);
                else if (t == typeof(float) && (value is int || value is double || value is decimal)) value = Convert.ToSingle(value);
                else if (t == typeof(uint) && value is int i && i >= 0) value = (uint)i;
                else if (value.GetType() != t) throw new ArgumentException("Expected " + t.Name + " for " + key);
                result.Add(key, value);
            }
            return result;
        }

        private static void WriteFields(object target, Dictionary<string, object> fields)
        {
            foreach (var field in fields) Set(target, field.Key, field.Value);
        }

        private static void VerifyFields(object target, Dictionary<string, object> fields)
        {
            foreach (var field in fields)
            {
                var actual = PropertyValue(Get(target, field.Key));
                var expected = PropertyValue(field.Value);
                if (expected is float f && actual is float result && Math.Abs(result - f) <= 0.001f) continue;
                if (!Equals(expected, actual)) throw new IOException($"{target.GetType().Name}.{field.Key}: expected {expected}, read {actual}.");
            }
        }
    }
}
