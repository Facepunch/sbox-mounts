using System;

namespace Prey;

// In here, so that these come before s&box's own types of the same names
using Vector3 = System.Numerics.Vector3;
using Quaternion = System.Numerics.Quaternion;

/// <summary>
/// The Apex's tentacles are 50 metres of straight tube, which the game bends by code to reach through its station. This
/// makes one that stands out of the ground: the tube's thick foot, and right out of that the last part of it, swaying,
/// or coming down on someone. All in the game's own space: metres, Z up, facing along Y.
/// </summary>
internal static class TentacleBend
{
	public const string Sway = "sway", Slam = "slam", Tip = "tip";
	public const float SwayLength = 8, SlamLength = 3.2f, SlamAt = 1.15f;

	/// <summary>The foot ends here, and the rest begins there: what's between is left out.</summary>
	public const float FootEnd = 6.5f, RestStart = 30;

	/// <summary>How much of the rest is inside the foot, so that the cut can't be seen.</summary>
	const float Sunk = 2.5f;

	const float Whole = 50;
	const float Tall = FootEnd - Sunk + Whole - RestStart;

	/// <summary>Whether what's at this place along the tube is there at all.</summary>
	public static bool Kept( float along ) => along is < FootEnd or > RestStart;

	/// <summary>How wide it is there, of how wide the game has it: the foot narrows to what comes out of it.</summary>
	public static float Girth( float along ) => along >= RestStart ? 1 : 1 - 0.68f * MathF.Sqrt( Math.Clamp( along / FootEnd, 0, 1 ) );

	/// <summary>How far up the tentacle something along the tube comes to be.</summary>
	static float Up( float along ) => along <= FootEnd ? along : along >= RestStart ? along - RestStart + FootEnd - Sunk : FootEnd - Sunk;

	/// <summary>How a place along the tube is moved and turned from how the tube lies there, straight along Y.</summary>
	public static (Vector3 Position, Quaternion Turn) At( string clip, float time, float along )
	{
		float up = Up( along );
		const float step = 0.25f;
		var position = Vector3.Zero;
		for ( float s = 0; s < up; s += step )
			position += Vector3.Transform( Vector3.UnitY, Bend( clip, time, s + step / 2 ) ) * Math.Min( step, up - s );
		// The foot goes a little into the ground
		return (position - Vector3.UnitZ * 0.6f, Bend( clip, time, up ));
	}

	/// <summary>Which way the tentacle goes this far up it.</summary>
	static Quaternion Bend( string clip, float time, float up )
	{
		float u = Math.Clamp( up / Tall, 0, 1 );
		float turn = MathF.Tau * time / SwayLength;
		// Upright at the foot, and further over toward the front the further up: a hook that sways, slower than its tip
		float forward = 0.02f + 2.3f * u * u + 0.22f * u * MathF.Sin( turn - 3 * u ) + 0.12f * u * MathF.Sin( 2 * turn - 5 * u );
		float side = 0.3f * u * MathF.Sin( turn + 1.3f - 4 * u ) + 0.1f * u * MathF.Sin( 3 * turn - 6 * u );

		if ( clip == Slam )
		{
			// Rears back, comes down all along its length, lies there a moment and gets up. It sways from the same start
			forward = 0.02f + 2.3f * u * u + 0.22f * u * MathF.Sin( -3 * u ) + 0.12f * u * MathF.Sin( -5 * u );
			side = 0.3f * u * MathF.Sin( 1.3f - 4 * u ) + 0.1f * u * MathF.Sin( -6 * u );
			float back = Ease( time / 0.8f ) * (1 - Ease( (time - 0.85f) / 0.3f ));
			float down = Ease( (time - 0.85f - 0.08f * u) / 0.3f ) * (1 - Ease( (time - 1.7f) / (SlamLength - 1.75f) ));
			float reared = -0.9f * u + 1.4f * u * u;
			// Over, down to the ground, and along it
			float lying = 2.2f * Ease( (u - 0.04f) * 2.8f ) - 0.63f * Ease( (u - 0.45f) / 0.25f );
			forward += (reared - forward) * back;
			forward += (lying - forward) * down;
			side *= 1 - Math.Max( back, down );
		}

		// From along Y to straight up, and then over
		return Quaternion.CreateFromAxisAngle( Vector3.UnitY, side ) * Quaternion.CreateFromAxisAngle( Vector3.UnitX, MathF.PI / 2 - forward );
	}

	static float Ease( float x )
	{
		x = Math.Clamp( x, 0, 1 );
		return x * x * (3 - 2 * x);
	}
}
