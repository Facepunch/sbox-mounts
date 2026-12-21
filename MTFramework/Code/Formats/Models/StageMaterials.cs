// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;

namespace DeadRising.Formats.Models;

// Inside the namespace so it wins over s&box's global Vector3.
using Vector3 = System.Numerics.Vector3;

public enum MaterialMode { Opaque, AlphaTest, Translucent, Hidden }

/// <summary>
/// How the mount draws one stage material. Color, Lightmap and Mask are index keys (or null). Sheen is how much
/// neutral sheen the mask adds to the colour, under the baked light (0 without a mask).
/// </summary>
public sealed record StageMaterial(MaterialMode Mode, string? Color, string? Lightmap, Vector3 LightmapScale, string? Mask = null, float Sheen = 0);

/// <summary>
/// Reads a stage material's flags and parameters. The meanings are hypotheses from a survey of all 4,772 stage
/// materials (see the design doc); each is one named constant, so a calibration ruling changes one line.
/// </summary>
public static class StageMaterials
{
    /// <summary>Set on 410 of 439 materials whose colour texture has full alpha (BC3): blended.</summary>
    public const uint TranslucentBit = 1u << 8;
    /// <summary>
    /// Set on 13 materials, all of them glass (the plazas' shop windows, alpha 87 of 255 on average): blended too.
    /// glass200 marks one material of its panes with bit 8 and the other, on the same texture, with this.
    /// </summary>
    public const uint TranslucentBit2 = 1u << 9;
    /// <summary>Set on 148 of 164 cut-out-looking materials: alpha tested.</summary>
    public const uint AlphaTestBit = 1u << 5;
    /// <summary>
    /// Set alone (without bit 5 or 8) on 18 materials, 14 of whose colour textures are cut-outs (10% of unflagged
    /// ones are): also alpha tested. Among them, the Entrance Plaza's copy of the far-hills panorama.
    /// </summary>
    public const uint AlphaTestBit2 = 1u << 7;
    /// <summary>Params[5..7], usually 1.5 / 1.3 / 1: taken as the lightmap's RGB scale.</summary>
    public const int LightmapScaleParam = 5;
    /// <summary>
    /// Params[1] on a masked material (0 on most, else usually 0.01–0.11), read as the strength of the sheen its
    /// greyscale mask (_mm) adds. An approximation: the game probably uses mask and param for a reflection the mount
    /// does not draw. Calibrated on the helipad deck, black in its texture and mid-grey in the game
    /// (refs/game-helipad.jpg). Applied to masked materials only; unmasked ones also carry params[1], and are left alone.
    /// </summary>
    public const int SheenParam = 1;
    /// <summary>
    /// An area's sky dome (sky.mod) has a material without textures; the game binds the area's own sky image,
    /// sky_im-00_&lt;variant&gt;.tex beside it. The same params give its brightness.
    /// </summary>
    public const string SkyModel = "sky.mod";
    public const string SkyTexture = "sky_im-00";

    /// <summary>The game's stage materials live under scroll/; props, characters and effects keep s&box's lit shader.</summary>
    public static bool AppliesTo(string modelPath) => modelPath.StartsWith("scroll/", StringComparison.Ordinal);

    /// <summary>The lightmap scale to draw with: the game's own only when its lightmap is applied, else neutral.</summary>
    public static Vector3 ScaleFor(StageMaterial m, bool lightmapApplied) => lightmapApplied ? m.LightmapScale : Vector3.One;

    public static StageMaterial Describe(MaterialDef def, string modelPath, TextureResolver textures)
    {
        // The stage 8 flyover has its own fixed dome. Its rim cuts through the
        // camera far plane over the helipad. Keep the camera-relative sky.mod.
        if (modelPath == "scroll/stage8/s800/s800_01.mod" &&
            def.Textures.TryGetValue(TextureSlot.Color, out var bitmap) && bitmap == "scroll/stage8/s800/s800_bm-24")
            return new StageMaterial(MaterialMode.Hidden, null, null, Vector3.One);

        var color = def.Textures.TryGetValue(TextureSlot.Color, out var c) ? textures.Resolve(c, modelPath) : null;
        if (color is null && IsSkyDome(modelPath) && textures.Resolve(modelPath[..^SkyModel.Length] + SkyTexture, modelPath) is { } sky)
            return new StageMaterial(MaterialMode.Opaque, sky, null, Scale(def));
        if (color is null)
            return new StageMaterial(MaterialMode.Hidden, null, null, Vector3.One);

        var lightmap = def.Textures.TryGetValue(TextureSlot.Lightmap, out var l) ? textures.Resolve(l, modelPath) : null;
        var scale = lightmap is not null ? Scale(def) : Vector3.One;

        var mode = ObjectMode(def);
        var mask = def.Textures.TryGetValue(TextureSlot.Mask, out var mk) ? textures.Resolve(mk, modelPath) : null;
        var sheen = mask is not null && def.Params.Length > SheenParam ? Math.Max(0f, def.Params[SheenParam]) : 0f;
        return new StageMaterial(mode, color, lightmap, scale, mask, sheen);
    }

    /// <summary>How a textured material blends: the same flag bits on stage and object materials.</summary>
    public static MaterialMode ObjectMode(MaterialDef def) =>
        (def.Flags & (TranslucentBit | TranslucentBit2)) != 0 ? MaterialMode.Translucent
        : (def.Flags & (AlphaTestBit | AlphaTestBit2)) != 0 ? MaterialMode.AlphaTest
        : MaterialMode.Opaque;

    /// <summary>
    /// The colour texture (index key) of an object, character or effect material, or null when the material isn't
    /// drawn as a surface. Object models carry each part twice, once textured and once with a bare material the game
    /// uses for another pass; drawing the bare copy too would fight the textured one for depth.
    /// </summary>
    public static string? ObjectColor(MaterialDef def, string modelPath, TextureResolver textures) =>
        def.Textures.TryGetValue(TextureSlot.Color, out var c) ? textures.Resolve(c, modelPath) : null;

    public static bool IsSkyDome(string modelPath) =>
        modelPath == SkyModel || modelPath.EndsWith("/" + SkyModel, StringComparison.Ordinal);

    static Vector3 Scale(MaterialDef def) => def.Params.Length >= LightmapScaleParam + 3
        ? new Vector3(def.Params[LightmapScaleParam], def.Params[LightmapScaleParam + 1], def.Params[LightmapScaleParam + 2])
        : Vector3.One;
}
