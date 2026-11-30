using Colourwave.Core;
using Colourwave.Services;

namespace Colourwave.ViewModels;

public sealed class DisplayViewModel : Observable
{
    DisplayInfo _info;
    bool _enabled = true, _isSelected, _isDefault, _isModified;
    string? _profileId;
    string _sourceName = "No profile";
    string _gammaStatus = "", _saturationBackend = "";
    double _mapLeft, _mapTop, _mapWidth, _mapHeight;

    public DisplayViewModel(DisplayInfo info, DisplayState? state)
    {
        _info = info;
        if (state != null)
        {
            if (state.Settings != null) Settings.CopyFrom(state.Settings);
            _enabled = state.Enabled;
            _profileId = state.ProfileId;
        }
        History.Reset(Settings);
        Groups = new[] { Params.Light, Params.Colour, Params.Channels, Params.Tone, Params.ChannelGamma, Params.Levels, Params.Balance }
            .ToDictionary(g => g, g => Params.InGroup(g).Select(p => new ParamViewModel(p, Settings)).ToList());
        var all = Groups.Values.SelectMany(x => x).ToDictionary(p => p.Info.Key);
        Quick = new[] { "brightness", "contrast", "gamma", "saturation", "vibrance", "temperature" }.Select(k => all[k]).ToList();
        CurveSide = new[] { "midtones", "shadows", "highlights", "blackPoint", "whitePoint" }.Select(k => all[k]).ToList();
        LevelsAll = new[] { "blackPoint", "whitePoint", "blackLevel", "whiteLevel" }.Select(k => all[k]).ToList();
    }

    public ColorSettings Settings { get; } = new();
    public History History { get; } = new();
    /// <summary>Settings before the last profile switch, for A/B comparison.</summary>
    public ColorSettings? PreviousSettings { get; set; }
    public string? PreviousName { get; set; }

    public Dictionary<string, List<ParamViewModel>> Groups { get; }
    public List<ParamViewModel> Quick { get; }
    public List<ParamViewModel> CurveSide { get; }
    public List<ParamViewModel> LevelsAll { get; }

    public DisplayInfo Info
    {
        get => _info;
        set { _info = value; Raise(); Raise(nameof(Name)); Raise(nameof(Subtitle)); Raise(nameof(Badge)); }
    }

    public string Key => _info.Key;
    public string Gdi => _info.GdiName;
    public string Name => _info.Name;
    public string Subtitle => $"{_info.Resolution} · {_info.Refresh}";
    public string Badge => _info.IsPrimary ? "Primary" : $"Display {_info.Number}";
    public string ShortLabel => $"{_info.Number}";

    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    public bool IsSelected { get => _isSelected; set => Set(ref _isSelected, value); }
    public bool IsDefault { get => _isDefault; set => Set(ref _isDefault, value); }
    public bool IsModified { get => _isModified; set => Set(ref _isModified, value); }
    public string? ProfileId { get => _profileId; set => Set(ref _profileId, value); }
    public string SourceName { get => _sourceName; set => Set(ref _sourceName, value); }
    public string GammaStatus { get => _gammaStatus; set => Set(ref _gammaStatus, value); }
    public string SaturationBackend { get => _saturationBackend; set => Set(ref _saturationBackend, value); }

    public double MapLeft { get => _mapLeft; set => Set(ref _mapLeft, value); }
    public double MapTop { get => _mapTop; set => Set(ref _mapTop, value); }
    public double MapWidth { get => _mapWidth; set => Set(ref _mapWidth, value); }
    public double MapHeight { get => _mapHeight; set => Set(ref _mapHeight, value); }

    public DisplayState ToState() => new() { Name = Name, ProfileId = ProfileId, Enabled = Enabled, Settings = Settings.Clone() };
}
