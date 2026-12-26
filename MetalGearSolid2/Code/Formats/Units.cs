
using System;

namespace Mgs2Tanker.Formats;

using System.Numerics; // inside the namespace so it beats s&box's global Vector3

/// <summary>
/// The one place MGS2 → s&amp;box space conversion lives. MGS2: mm, Y-up. s&amp;box: inches, Z-up. A pure rotation.
/// MGS2 stores normals (and winding, see <see cref="MeshFixups.RenderIndices"/>) facing away from the visible side,
/// so normals are turned round here.
/// </summary>
public static class Units
{
	public const float Scale = 1f / 25.4f;

	public static Vector3 ToSbox( Vector3 p ) => new Vector3( p.X, -p.Z, p.Y ) * Scale;
	public static Vector3 NormalToSbox( Vector3 n ) => -new Vector3( n.X, -n.Z, n.Y );

	/// <summary>Turns s&amp;box space by the same rotation <see cref="ToSbox"/> applies: a quarter turn about X.</summary>
	static readonly Quaternion Axes = Quaternion.CreateFromAxisAngle( Vector3.UnitX, MathF.PI / 2 );

	/// <summary>
	/// A script rotation (4096ths of a turn about X, Y, Z) in MGS2 space: Z first, then X, then Y. The order and
	/// direction were chosen as the ones that keep rotated Tanker props out of walls.
	/// </summary>
	public static Quaternion RotationMgs( Vector3 r4096 )
	{
		static Quaternion About( Vector3 axis, float units ) => Quaternion.CreateFromAxisAngle( axis, units / 4096f * MathF.Tau );
		return About( Vector3.UnitY, r4096.Y ) * About( Vector3.UnitX, r4096.X ) * About( Vector3.UnitZ, r4096.Z );
	}

	/// <summary>The same rotation in s&amp;box space.</summary>
	public static Quaternion RotationToSbox( Vector3 r4096 ) => Axes * RotationMgs( r4096 ) * Quaternion.Conjugate( Axes );

	/// <summary>An MGS2-space rotation (a bone's, say) as the same rotation in s&amp;box space.</summary>
	public static Quaternion QuatToSbox( Quaternion q ) => Axes * q * Quaternion.Conjugate( Axes );

	/// <summary>Per-axis scale in s&amp;box's local axes (Y and Z swap; signs don't matter for scale).</summary>
	public static Vector3 ScaleToSbox( Vector3 s ) => new( s.X, s.Z, s.Y );
}
