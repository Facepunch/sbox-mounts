using System;

namespace Mgs2Tanker.Formats;

/// <summary>
/// What the Tanker stages are seen against: a dark teal night and the sea under the ship. The game draws these with
/// fog cards and a sea fade rather than a sky model, so the mount stands in for them with these colours (sRGB, 0–255).
/// </summary>
public static class Backdrop
{
	/// <summary>The night and the fog: the fog card's colour (<c>w00_col_fog</c>).</summary>
	public static readonly (int R, int G, int B) Sky = (17, 33, 33);

	/// <summary>The sea: the colour the deck's edge fades to (<c>w00_fade2sea</c>).</summary>
	public static readonly (int R, int G, int B) Sea = (12, 27, 27);

	/// <summary>
	/// The waterline, MGS2 mm: just under the aft hull's lowest point (w00a reaches −19174). An estimate: the files
	/// don't place the sea; the hull is modelled down to about here.
	/// </summary>
	public const float WaterlineY = -19200;

	/// <summary>
	/// Whether a stage gets a sea: only when all of it lies above the waterline. The engine room and the holds go
	/// below it, and a sea there would cut through their rooms.
	/// </summary>
	public static bool HasSea( float levelMinY ) => levelMinY > WaterlineY;

	/// <summary>An sRGB channel (0–255) as linear light (0–1), for shaders and fog that take linear colour.</summary>
	public static float Linear( int srgb )
	{
		float c = srgb / 255f;
		return c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f );
	}
}
