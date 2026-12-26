using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Vise.Manager;

internal enum Control { Link, Status, Button, ReadOnly, Toggle, Slider, Choice, Text, Key, Color }

// One descriptor per annotated member, owned exclusively by the current mod instance.
internal sealed class Setting
{
    private readonly object _target;
    private readonly PropertyInfo? _property;
    private readonly MethodInfo? _action;
    private readonly SettingRangeAttribute? _range;
    private readonly string[] _choices = [];
    private readonly object? _default;
    private Type Type => _property!.PropertyType;
    internal string Name => (_property as MemberInfo ?? _action!).Name;
    internal SettingAttribute Info { get; }
    internal Control Kind { get; private set; } = Control.ReadOnly;
    internal bool Editable => Kind is not (Control.ReadOnly or Control.Button);
    internal object? Value { get; private set; }

    internal Setting(object target, MethodInfo action, SettingActionAttribute info)
    {
        _target = target;
        _action = action;
        Kind = Control.Button;
        Info = new(info.Label) { Category = info.Category, Description = info.Description, Order = info.Order };
    }

    internal Setting(object target, PropertyInfo property, SettingAttribute info, Action<string> warn)
    {
        _target = target;
        _property = property;
        Info = info;
        if (property.GetMethod?.IsPublic != true || property.GetIndexParameters().Length != 0)
            return;

        try
        {
            _default = Value = property.GetValue(target);
            if (property.SetMethod?.IsPublic != true)
                return;

            if (Type == typeof(bool)) Kind = Control.Toggle;
            else if (Type == typeof(KeyBind)) Kind = Control.Key;
            else if (Type == typeof(SettingColor)) Kind = Control.Color;
            else if (Type == typeof(string))
            {
                _choices = property.GetCustomAttribute<SettingOptionsAttribute>()?.Options ?? [];
                Kind = _choices.Length > 0 ? Control.Choice : Control.Text;
            }
            else if (Type.IsEnum && !Type.IsDefined(typeof(FlagsAttribute)))
            {
                _choices = Enum.GetNames(Type);
                if (_choices.Length > 0)
                    Kind = Control.Choice;
            }
            else if (Type == typeof(int) || Type == typeof(long) || Type == typeof(float) || Type == typeof(double))
            {
                var range = property.GetCustomAttribute<SettingRangeAttribute>();
                if (range != null && double.IsFinite(range.Min) && double.IsFinite(range.Max) &&
                    range.Min <= range.Max && (!Integral || Math.Ceiling(range.Min) <= range.Max))
                    _range = range;
                else if (range != null)
                    warn($"Ignoring invalid range for {Name}.");
                Kind = Control.Slider;
            }
        }
        catch (Exception ex) { warn($"Cannot inspect {Name}: {ex.Message}"); }
    }

    internal void Invoke() => _action!.Invoke(_target, null);
    internal void Reset() => Set(_default);

    internal void Set(object? value)
    {
        if (Editable && !Equals(Value, value))
            _property!.SetValue(_target, value);
    }

    internal bool Refresh(Action<string> warn)
    {
        if (!Editable)
            return false;
        try
        {
            var current = _property!.GetValue(_target);
            if (Equals(current, Value))
                return false;
            Value = current;
            return true;
        }
        catch (Exception ex)
        {
            Kind = Control.ReadOnly;
            warn($"Cannot read {Name}: {ex.Message}");
            return false;
        }
    }

    private bool Integral => Type == typeof(int) || Type == typeof(long);
    private double Limit => Type == typeof(float) ? float.MaxValue : double.MaxValue;
    private double Min => Math.Clamp(_range?.Min ?? -Limit, -Limit, Limit);
    private double Max => Math.Clamp(_range?.Max ?? Limit, -Limit, Limit);

    // Keep integers exact through edits, including long values above 2^53.
    private object Integer(decimal input, Action<string>? warn = null)
    {
        long min = Type == typeof(int) ? int.MinValue : long.MinValue;
        long max = Type == typeof(int) ? int.MaxValue : long.MaxValue;
        if (_range != null)
        {
            min = Math.Clamp(long.CreateSaturating(Math.Ceiling(Min)), min, max);
            max = Math.Clamp(long.CreateSaturating(Math.Floor(Max)), min, max);
        }
        decimal result = Math.Clamp(input, min, max);
        if (input != result)
            warn?.Invoke($"Clamped {Name} to {result}.");
        if (Type == typeof(int))
            return (int)result;
        return (long)result;
    }

    private object Real(double input, Action<string>? warn = null)
    {
        double result = Math.Clamp(input, Min, Max);
        if (input != result)
            warn?.Invoke($"Clamped {Name} to {result}.");
        if (Type == typeof(float))
            return (float)result;
        return result;
    }

    internal void Adjust(int direction, int channel)
    {
        double step = _range?.Step ?? 0;
        if (!double.IsFinite(step) || step <= 0)
            step = Integral ? 1 : .1;

        switch (Kind)
        {
            case Control.Toggle:
                Set(!(bool)Value!);
                break;
            case Control.Choice:
                int index = Array.IndexOf(_choices, Value?.ToString());
                Set(Choice(_choices[(index + direction + _choices.Length) % _choices.Length]));
                break;
            case Control.Slider when Integral:
                long delta = Math.Max(1L, long.CreateSaturating(Math.Round(step)));
                Set(Integer(Convert.ToDecimal(Value) + direction * delta));
                break;
            case Control.Slider:
                Set(Real(Convert.ToDouble(Value) + direction * step));
                break;
            case Control.Color:
                var c = (SettingColor)Value!;
                byte Change(byte b) => (byte)Math.Clamp(b + direction, 0, 255);
                Set(channel switch
                {
                    0 => c with { R = Change(c.R) },
                    1 => c with { G = Change(c.G) },
                    2 => c with { B = Change(c.B) },
                    _ => c with { A = Change(c.A) }
                });
                break;
        }
    }

    private object Choice(string text)
    {
        if (!_choices.Contains(text))
            throw new FormatException("Unknown choice.");
        return Type.IsEnum ? Enum.Parse(Type, text) : text;
    }

    internal void Read(JsonElement json, Action<string> warn)
    {
        object? value = Kind switch
        {
            Control.Toggle => json.GetBoolean(),
            Control.Choice => Choice(json.GetString()!),
            Control.Text => json.GetString() ?? throw new FormatException(),
            Control.Key => ConfigFile.ReadKey(json),
            Control.Color => new SettingColor(json.GetProperty("R").GetByte(), json.GetProperty("G").GetByte(),
                json.GetProperty("B").GetByte(), json.GetProperty("A").GetByte()),
            Control.Slider when Integral => Integer(json.GetInt64(), warn),
            Control.Slider => Real(json.GetDouble(), warn),
            _ => throw new InvalidOperationException()
        };
        Set(value);
        Refresh(warn);
    }

    internal void Write(Utf8JsonWriter json)
    {
        json.WritePropertyName(Name);
        switch (Value)
        {
            case bool b: json.WriteBooleanValue(b); break;
            case int i: json.WriteNumberValue(i); break;
            case long l: json.WriteNumberValue(l); break;
            case float f when float.IsFinite(f): json.WriteNumberValue(f); break;
            case double d when double.IsFinite(d): json.WriteNumberValue(d); break;
            case KeyBind key: ConfigFile.WriteKey(json, key); break;
            case SettingColor c:
                json.WriteStartObject();
                json.WriteNumber("R", c.R);
                json.WriteNumber("G", c.G);
                json.WriteNumber("B", c.B);
                json.WriteNumber("A", c.A);
                json.WriteEndObject();
                break;
            default: json.WriteStringValue(Value?.ToString()); break;
        }
    }

    internal float Fraction => Kind == Control.Slider && _range != null && Max > Min
        ? (float)Math.Clamp((Convert.ToDouble(Value) - Min) / (Max - Min), 0, 1)
        : -1;

    internal string Display()
    {
        try
        {
            if (Kind == Control.ReadOnly && _property?.GetMethod?.IsPublic == true && _property.GetIndexParameters().Length == 0)
                return _property.GetValue(_target)?.ToString() ?? "";
            return Value switch
            {
                KeyBind key => Keys.Name(key),
                float f => f.ToString("G6", CultureInfo.InvariantCulture),
                double d => d.ToString("G9", CultureInfo.InvariantCulture),
                _ => Value?.ToString() ?? ""
            };
        }
        catch { return ""; }
    }
}
