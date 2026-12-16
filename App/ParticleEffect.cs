using System;
using System.Collections.Generic;

namespace UtilMaster3000;

// ======================================================
// AN EFFECT OF YOUR OWN  (settings.Wallpaper.Effects)
// Particles for the desktop background, set up like a Roblox ParticleEmitter: a flipbook picture, how many, how they fly,
// and how size, see-through and colour change over each one's life. Made in UI/EffectEditorWindow.cs, drawn by
// Wallpaper/Particles.cs. Distances are pixels on a screen 1080 high; directions are degrees (0 right, -90 up).
// ======================================================

public sealed class ParticleEffect
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "My effect";

    // The flipbook: the user's own picture (empty: a soft dot the program draws), cut into columns x rows.
    public string Texture { get; set; } = "";
    public int Columns { get; set; } = 1;
    public int Rows { get; set; } = 1;
    public string Mode { get; set; } = "loop";      // loop, once (over the life), pingpong, random
    public double FpsMin { get; set; } = 24;
    public double FpsMax { get; set; } = 24;
    public bool StartRandom { get; set; }

    public int Count { get; set; } = 24;            // on a click
    public double Rate { get; set; } = 40;          // a second, while moving, held or all the time
    public double LifeMin { get; set; } = 0.6;
    public double LifeMax { get; set; } = 1.2;
    public double SpeedMin { get; set; } = 60;
    public double SpeedMax { get; set; } = 240;
    public double Direction { get; set; } = -90;
    public double Spread { get; set; } = 360;
    public double Radius { get; set; }              // born anywhere this close
    public string Area { get; set; } = "screen";    // where "all the time" puts them: screen, top, bottom

    public double GravityX { get; set; }
    public double GravityY { get; set; }
    public double Drag { get; set; } = 1.5;
    public double RotationMin { get; set; }
    public double RotationMax { get; set; }
    public double SpinMin { get; set; }
    public double SpinMax { get; set; }

    /// <summary>0: laid over what is behind. 1: added to it, as light (black in the picture disappears).</summary>
    public double LightEmission { get; set; } = 1;

    public List<NumberKey> Size { get; set; } = new() { new(0, 24), new(1, 8) };
    public List<NumberKey> Transparency { get; set; } = new() { new(0, 0), new(1, 1) };
    public List<ColourKey> Colour { get; set; } = new() { new(0, "#FFFFFF"), new(1, "#FFFFFF") };

    /// <summary>Ready-made starting points (no pictures: the soft dot).</summary>
    public static ParticleEffect[] Presets() => new[]
    {
        new ParticleEffect
        {
            Name = "Sparks", Count = 36, Rate = 70, LifeMin = 0.35, LifeMax = 0.9, SpeedMin = 120, SpeedMax = 420, GravityY = 500, Drag = 1,
            Size = new() { new(0, 14), new(1, 3) }, Transparency = new() { new(0, 0), new(0.6, 0.1), new(1, 1) },
            Colour = new() { new(0, "#FFF3C0"), new(0.5, "#FF9A3C"), new(1, "#E2362B") }
        },
        new ParticleEffect
        {
            Name = "Fire", Count = 30, Rate = 70, LifeMin = 0.5, LifeMax = 1.1, SpeedMin = 30, SpeedMax = 100, Spread = 40, Radius = 10, GravityY = -140,
            Size = new() { new(0, 34), new(0.4, 56), new(1, 8) }, Transparency = new() { new(0, 0.35), new(0.6, 0.55), new(1, 1) },
            Colour = new() { new(0, "#FFE27A"), new(0.45, "#FF6A1F"), new(1, "#5A1020") }
        },
        new ParticleEffect
        {
            Name = "Smoke", Count = 14, Rate = 18, LifeMin = 1.4, LifeMax = 2.6, SpeedMin = 25, SpeedMax = 70, Spread = 50, Radius = 8, Drag = 0.6, LightEmission = 0,
            Size = new() { new(0, 36), new(1, 150) }, Transparency = new() { new(0, 0.55), new(1, 1) },
            Colour = new() { new(0, "#B9BBC4"), new(1, "#60626C") }
        },
        new ParticleEffect
        {
            Name = "Confetti", Count = 70, Rate = 60, LifeMin = 1.2, LifeMax = 2.2, SpeedMin = 220, SpeedMax = 640, Spread = 100, GravityY = 620, Drag = 1.8, LightEmission = 0,
            SpinMin = -400, SpinMax = 400, Size = new() { new(0, 16), new(1, 14) }, Transparency = new() { new(0, 0), new(0.8, 0), new(1, 1) },
            Colour = new() { new(0, "#FF4F81"), new(0.33, "#FFD23F"), new(0.66, "#3BCEAC"), new(1, "#5B7CFF") }
        },
        new ParticleEffect
        {
            Name = "Snow", Count = 40, Rate = 30, LifeMin = 9, LifeMax = 14, SpeedMin = 40, SpeedMax = 90, Direction = 90, Spread = 24, Drag = 0, Area = "top", LightEmission = 0.4,
            Size = new() { new(0, 11), new(1, 9) }, Transparency = new() { new(0, 0.15), new(0.85, 0.2), new(1, 1) }
        }
    };

    /// <summary>
    /// Set up to show a picture of the user's as it is, in its own colours, large, where it is born: a sheet of frames
    /// plays once through (an explosion, a splash); a single picture pops open and fades (a flash, a star).
    /// </summary>
    public void Suit(int frames, bool black)
    {
        LightEmission = black ? 1 : 0;           // (added as light, a black ground disappears)
        Colour = new() { new(0, "#FFFFFF"), new(1, "#FFFFFF") };
        Mode = "once";
        Count = 1;
        Rate = 8;
        SpeedMin = SpeedMax = 0;
        GravityX = GravityY = Drag = Radius = 0;
        RotationMin = RotationMax = SpinMin = SpinMax = 0;

        if (frames > 1)
        {
            LifeMin = LifeMax = Math.Round(Math.Clamp(frames / 24.0, 0.2, 8), 1);
            Size = new() { new(0, 260), new(1, 260) };
            Transparency = new() { new(0, 0), new(1, 0) };
        }
        else
        {
            LifeMin = LifeMax = 0.7;
            Size = new() { new(0, 80), new(0.25, 300), new(1, 230) };
            Transparency = new() { new(0, 0), new(0.55, 0), new(1, 1) };
        }
    }

    public ParticleEffect Copy() => System.Text.Json.JsonSerializer.Deserialize<ParticleEffect>(System.Text.Json.JsonSerializer.Serialize(this))!;
}

/// <summary>A value at a moment of a particle's life (0 born, 1 gone).</summary>
public sealed class NumberKey
{
    public NumberKey() { }

    public NumberKey(double t, double v) => (T, V) = (t, v);

    public double T { get; set; }
    public double V { get; set; }
}

public sealed class ColourKey
{
    public ColourKey() { }

    public ColourKey(double t, string c) => (T, C) = (t, c);

    public double T { get; set; }
    public string C { get; set; } = "#FFFFFF";
}
