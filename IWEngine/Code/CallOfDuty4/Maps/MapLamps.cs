using IWEngine.CallOfDuty4.Formats;

namespace IWEngine.CallOfDuty4;

/// <summary>The lamps of a map, of which the first is the sun.</summary>
sealed class MapLamps( ZoneLamp[] lamps )
{
	public bool IsSun( int lamp ) => lamp < lamps.Length && lamps[lamp].Shape == ZoneLamp.Kind.Sun;
	public Vector3 ColorOf( int lamp ) => lamp >= lamps.Length ? Vector3.Zero : new( lamps[lamp].Color[0], lamps[lamp].Color[1], lamps[lamp].Color[2] );
	public float Shine( int lamp, Vector3 at, Vector3 facing ) => lamp >= lamps.Length ? 0 : lamps[lamp].Shine( at.x, at.y, at.z, facing.x, facing.y, facing.z );
}
