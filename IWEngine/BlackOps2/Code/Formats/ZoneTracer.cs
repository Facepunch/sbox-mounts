namespace BlackOps2.Formats;

/// <summary>The streak that some of a gun's bullets leave.</summary>
/// <param name="Every">One in how many bullets has one.</param>
/// <param name="Speed">How fast it flies, in units a second.</param>
/// <param name="Length">How long it is at most.</param>
/// <param name="ScrewRadius">How wide it turns around its path, if it does.</param>
/// <param name="ScrewDistance">How far it gets in one turn.</param>
/// <param name="Colors">Red, green, blue and alpha from its end to its tip.</param>
public sealed record ZoneTracer( string Name, int Type, ZoneMaterial Material, int Every, float Speed, float Length, float Width, float ScrewRadius, float ScrewDistance, float FadeTime, float FadeScale, (float R, float G, float B, float A)[] Colors )
{
	const int ColorCount = 5;

	public static ZoneTracer Read( Zone zone, ZonePtr at )
	{
		float Number( int offset ) => zone.F32( at.At( offset ) );
		var colors = new (float, float, float, float)[ColorCount];
		for ( int i = 0; i < ColorCount; i++ ) colors[i] = (Number( 48 + i * 16 ), Number( 52 + i * 16 ), Number( 56 + i * 16 ), Number( 60 + i * 16 ));
		return new( zone.String( at ), (int)zone.U32( at.At( 4 ) ), zone.AssetAt<ZoneMaterial>( at.At( 8 ) ), (int)zone.U32( at.At( 12 ) ),
			Number( 16 ), Number( 20 ), Number( 24 ), Number( 28 ), Number( 32 ), Number( 36 ), Number( 40 ), colors );
	}
}
