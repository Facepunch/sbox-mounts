// Shared with the s&box mount: compiled by both s&box and the .NET test library.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DeadRising.Formats.Export;

// Inside the namespace so these win over s&box's global Vector types.
using Vector2 = System.Numerics.Vector2;
using Vector3 = System.Numerics.Vector3;
using Vector4 = System.Numerics.Vector4;

public static class CoordinateSystem
{
    // MT Framework stage data is right-handed: +Y up, +Z forward, +X to the left, in centimetres. (Taking it for
    // left-handed mirrors the mall: its plazas run round Leisure Park the wrong way and its signs read backwards.)
    // Triangles are front-facing where their corners turn counter-clockwise about the vertex normal, as in glTF and s&box.

    /// <summary>MT → glTF (right-handed, Y-up, +Z forward, metres): the same axes, so only the units change.</summary>
    public const float CentimetresToMetres = 0.01f;

    public static Vector3 MtToGltf(Vector3 p) => p * CentimetresToMetres;

    public static Vector3 MtDirectionToGltf(Vector3 n) => n;

    public const float CentimetresPerInch = 2.54f;

    /// <summary>MT (Y-up, cm; +Z forward, +X left) to s&box (Z-up, inches; +X forward, +Y left). Both are right-handed,
    /// so this is a rotation and triangle winding stays as it is.</summary>
    public static Vector3 MtToSbox(Vector3 p) => new(p.Z / CentimetresPerInch, p.X / CentimetresPerInch, p.Y / CentimetresPerInch);

    public static Vector3 MtDirectionToSbox(Vector3 n) => new(n.Z, n.X, n.Y);
}
