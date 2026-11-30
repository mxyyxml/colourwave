using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Colourwave.Core;

namespace Colourwave.ViewModels;

/// <summary>One slider row bound live to a display's <see cref="ColorSettings"/>.</summary>
public sealed class ParamViewModel : Observable
{
    public ParamInfo Info { get; }
    public ColorSettings Target { get; }

    public ParamViewModel(ParamInfo info, ColorSettings target)
    {
        Info = info; Target = target;
        Target.PropertyChanged += OnTargetChanged;
        if (info.Gradient != null)
        {
            var b = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            for (int i = 0; i < info.Gradient.Length; i++)
                b.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(info.Gradient[i]), i / (double)(info.Gradient.Length - 1)));
            b.Freeze();
            Gradient = b;
        }
        Reset = new RelayCommand(() => Value = Info.Default);
    }

    void OnTargetChanged(object? s, PropertyChangedEventArgs e)
    {
        Raise(nameof(Value)); Raise(nameof(Text)); Raise(nameof(IsModified));
        Raise(nameof(FillLeft)); Raise(nameof(FillMid)); Raise(nameof(FillRight));
    }

    public string Label => Info.Label;
    public string Tooltip => Info.Tooltip;
    public double Min => Info.Min;
    public double Max => Info.Max;
    public double Step => Info.Step;
    public Brush? Gradient { get; }
    public bool HasGradient => Gradient != null;
    public RelayCommand Reset { get; }

    public double Value
    {
        get => Target[Info.Key];
        set => Target[Info.Key] = value;
    }

    public string Text
    {
        get => string.Format(CultureInfo.CurrentCulture, Info.Format, Value);
        set
        {
            var cleaned = new string((value ?? "").Where(c => char.IsDigit(c) || c is '-' or '+' or '.' or ',').ToArray()).Replace(',', '.');
            if (double.TryParse(cleaned, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)) Value = v;
            else Raise();
        }
    }

    public bool IsModified => Value != Info.Default;

    double Frac(double v) => (v - Info.Min) / (Info.Max - Info.Min);
    (double Lo, double Hi) Span()
    {
        double a = Frac(Info.Default), b = Frac(Value);
        return (Math.Min(a, b), Math.Max(a, b));
    }
    public GridLength FillLeft => new(Span().Lo, GridUnitType.Star);
    public GridLength FillMid => new(Span().Hi - Span().Lo, GridUnitType.Star);
    public GridLength FillRight => new(1 - Span().Hi, GridUnitType.Star);
}
