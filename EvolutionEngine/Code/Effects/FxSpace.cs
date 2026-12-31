using System;

namespace EvolutionEngine;

/// <summary>From the game's metres, with y up, to the engine's inches, with z up. What points along z in the game points forward here.</summary>
internal static class FxSpace
{
	public static Vector3 Direction( float[] v ) => v.Length < 3 ? default : ModelLoader.ToWorld( new Vector3( v[0], v[1], v[2] ) );
	public static Vector3 Position( float[] v ) => Direction( v ) * ModelLoader.InchesPerMeter;
	/// <summary>An amount along each axis, which has no direction.</summary>
	public static Vector3 Size( float[] v ) => v.Length < 3 ? default : new( v[2], v[0], v[1] );
	/// <summary>The same turn around the axes of the engine.</summary>
	public static Rotation Turn( float[] q )
	{
		if ( q.Length < 4 ) return Rotation.Identity;
		// The axes are mirrored, which turns rotations around.
		var axis = -ModelLoader.ToWorld( new Vector3( q[0], q[1], q[2] ) );
		return new Rotation( axis.x, axis.y, axis.z, q[3] ).Normal;
	}
}
