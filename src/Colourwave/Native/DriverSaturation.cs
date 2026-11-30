namespace Colourwave.Native;

/// <summary>GPU-driver saturation control. Applied by the driver after composition, so it works in exclusive fullscreen.</summary>
internal interface IDriverSaturation
{
    string Name { get; }
    /// <summary>False when the driver can only increase saturation (NVIDIA Digital Vibrance).</summary>
    bool CanDesaturate { get; }
    /// <summary>Current level for a GDI display (\\.\DISPLAYn), or null if that display is not driven by this GPU.</summary>
    int? GetLevel(string gdi);
    /// <summary>Driver level for a saturation factor (1 = unchanged), relative to the user's original level.</summary>
    int LevelFor(string gdi, double factor, int original);
    bool SetLevel(string gdi, int level);
}
