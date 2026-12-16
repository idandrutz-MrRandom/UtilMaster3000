using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Media3D;

namespace UtilMaster3000;

// ======================================================
// BENDING THE PICTURE
// Small programs for the graphics card that move or recolour what is already drawn, so they work on anything: a video, a
// photo, a drawn scene. Their source is here; Windows' own compiler turns it into the card's code when first used.
//   Bend? water = Shaders.Make(Shaders.Ripples);  element.Effect = water;  water.Set(0, x, y, age, strength);
// Places are given 0..1 across and down; register 8 holds (width / height, strength, size).
// ======================================================

internal static class Shaders
{
    // Up to eight rings of water at once (registers 0..7: place, age in seconds, strength).
    public const string Ripples = @"
sampler2D picture : register(s0);
float4 ripple[8] : register(c0);
float4 shape : register(c8);
float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 offset = 0;
    float light = 0;
    for (int i = 0; i < 8; i++)
    {
        float4 p = ripple[i];
        float2 d = uv - p.xy;
        d.x *= shape.x;
        float far = length(d) + 0.00001;
        float ring = far - p.z * 0.4 * shape.z;
        float height = exp(-ring * ring / (0.0016 * shape.z * shape.z)) * p.w * saturate(1 - p.z / 1.8);
        float wave = sin(ring * 115 / shape.z) * height;
        offset += d / far * wave;
        light += wave;
    }
    offset.x /= shape.x;
    float4 colour = tex2D(picture, uv - offset * 0.024 * shape.y);
    colour.rgb += light * 0.14 * shape.y;
    return colour;
}";

    // Register 0: the pointer (place), the glass's radius (of the height), how much of it is there.
    public const string Lens = @"
sampler2D picture : register(s0);
float4 hand : register(c0);
float4 shape : register(c8);
float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 d = uv - hand.xy;
    d.x *= shape.x;
    float far = length(d);
    float inside = 1 - smoothstep(hand.z * 0.8, hand.z, far);
    float2 from = lerp(uv, hand.xy + (uv - hand.xy) * (1 - 0.5 * hand.w), inside);
    float4 colour = tex2D(picture, from);
    float rim = smoothstep(hand.z * 0.94, hand.z, far) - smoothstep(hand.z, hand.z * 1.04, far);
    colour.rgb += rim * 0.35 * saturate(hand.w * 2);
    return colour;
}";

    public const string Swirl = @"
sampler2D picture : register(s0);
float4 hand : register(c0);
float4 shape : register(c8);
float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 d = uv - hand.xy;
    d.x *= shape.x;
    float near = saturate(1 - length(d) / hand.z);
    float angle = near * near * hand.w * 3.2;
    float s, c;
    sincos(angle, s, c);
    d = float2(d.x * c - d.y * s, d.x * s + d.y * c);
    d.x /= shape.x;
    return tex2D(picture, hand.xy + d);
}";

    // Black and white everywhere but round the pointer.
    public const string Colour = @"
sampler2D picture : register(s0);
float4 hand : register(c0);
float4 shape : register(c8);
float4 main(float2 uv : TEXCOORD) : COLOR
{
    float2 d = uv - hand.xy;
    d.x *= shape.x;
    float keep = 1 - smoothstep(hand.z * 0.55, hand.z, length(d));
    float4 colour = tex2D(picture, uv);
    float grey = dot(colour.rgb, float3(0.299, 0.587, 0.114));
    colour.rgb = lerp(colour.rgb, lerp(grey.xxx, colour.rgb, keep), hand.w);
    return colour;
}";

    private static readonly Dictionary<string, byte[]?> Compiled = new();

    /// <summary>Whether this computer's card can run them (without it the drawn effects still work).</summary>
    public static bool Supported => RenderCapability.IsPixelShaderVersionSupported(3, 0);

    public static Bend? Make(string source)
    {
        byte[]? code = Compile(source);

        if (code == null)
            return null;

        PixelShader shader = new();
        shader.SetStreamSource(new MemoryStream(code));
        return new Bend(shader);
    }

    /// <summary>The card's code for this source; null (and a line in the log) when it cannot be made.</summary>
    public static byte[]? Compile(string source)
    {
        lock (Compiled)
        {
            if (Compiled.TryGetValue(source, out byte[]? done))
                return done;

            byte[] text = System.Text.Encoding.ASCII.GetBytes(source);
            byte[]? code = null;

            try
            {
                int result = D3DCompile(text, text.Length, null, IntPtr.Zero, IntPtr.Zero, "main", "ps_3_0", 1 << 15 /* as fast as can be */, 0, out IBlob? made, out IBlob? errors);

                if (result >= 0 && made != null)
                {
                    code = new byte[(int)made.GetBufferSize()];
                    Marshal.Copy(made.GetBufferPointer(), code, 0, code.Length);
                }
                else
                    WallpaperEngine.Log("an effect could not be made: " + (errors == null ? "0x" + result.ToString("X8") : Marshal.PtrToStringAnsi(errors.GetBufferPointer())));
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
            {
                WallpaperEngine.Log("Windows' effect compiler is missing: " + ex.Message);
            }

            return Compiled[source] = code;
        }
    }

    [ComImport, Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IBlob
    {
        [PreserveSig] IntPtr GetBufferPointer();
        [PreserveSig] nint GetBufferSize();
    }

    [DllImport("d3dcompiler_47.dll")]
    private static extern int D3DCompile(byte[] source, nint size, [MarshalAs(UnmanagedType.LPStr)] string? name, IntPtr defines, IntPtr include,
        [MarshalAs(UnmanagedType.LPStr)] string entry, [MarshalAs(UnmanagedType.LPStr)] string target, uint flags, uint moreFlags, out IBlob? code, out IBlob? errors);
}

/// <summary>One of the programs above, on an element: its numbers are set by register (four to each).</summary>
internal sealed class Bend : ShaderEffect
{
    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(Bend), 0);

    private static readonly DependencyProperty[] Registers = Make();

    private static DependencyProperty[] Make()
    {
        DependencyProperty[] made = new DependencyProperty[9];

        for (int i = 0; i < made.Length; i++)
            made[i] = DependencyProperty.Register("Register" + i, typeof(Point4D), typeof(Bend), new UIPropertyMetadata(new Point4D(), PixelShaderConstantCallback(i)));

        return made;
    }

    public Bend(PixelShader shader)
    {
        PixelShader = shader;
        UpdateShaderValue(InputProperty);

        foreach (DependencyProperty register in Registers)
            UpdateShaderValue(register);
    }

    public System.Windows.Media.Brush Input
    {
        get => (System.Windows.Media.Brush)GetValue(InputProperty);
        set => SetValue(InputProperty, value);
    }

    public void Set(int register, double a, double b, double c, double d) => SetValue(Registers[register], new Point4D(a, b, c, d));
}
