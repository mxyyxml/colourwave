using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Colourwave.Core;

/// <summary>A full set of colour adjustments. Missing keys mean "default". Raises <see cref="Changed"/> on any edit.</summary>
public sealed class ColorSettings : INotifyPropertyChanged
{
    Dictionary<string, double> _values = new();

    public Dictionary<string, double> Values
    {
        get => _values;
        set => _values = (value ?? new()).Where(kv => Params.ByKey.ContainsKey(kv.Key))
            .ToDictionary(kv => kv.Key, kv => Params.ByKey[kv.Key].Clamp(kv.Value));
    }

    public CurveSet Curves { get; set; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>Raised after any value or curve edit (including bulk edits).</summary>
    public event Action? Changed;

    [JsonIgnore]
    public double this[string key]
    {
        get => _values.TryGetValue(key, out var v) ? v : Params.ByKey[key].Default;
        set
        {
            var p = Params.ByKey[key];
            var c = p.Clamp(Math.Round(value / p.Step) * p.Step);
            if (this[key] == c) return;
            if (c == p.Default) _values.Remove(key); else _values[key] = c;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            Changed?.Invoke();
        }
    }

    [JsonIgnore] public bool IsDefault => _values.Count == 0 && Curves.IsIdentity;

    public ColorSettings Clone() => new() { _values = new(_values), Curves = Curves.Clone() };

    /// <summary>Replace all values with another set (one change notification).</summary>
    public void CopyFrom(ColorSettings other)
    {
        _values = new(other._values);
        Curves = other.Curves.Clone();
        NotifyAll();
    }

    public void Reset() { _values.Clear(); Curves = new(); NotifyAll(); }

    public void ResetGroup(string group)
    {
        foreach (var p in Params.InGroup(group)) _values.Remove(p.Key);
        NotifyAll();
    }

    /// <summary>Call after mutating <see cref="Curves"/> in place.</summary>
    public void NotifyAll()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Curves)));
        Changed?.Invoke();
    }

    public bool SameAs(ColorSettings o) =>
        _values.Count == o._values.Count && _values.All(kv => o._values.TryGetValue(kv.Key, out var v) && v == kv.Value)
        && Json.Serialize(Curves) == Json.Serialize(o.Curves);
}
