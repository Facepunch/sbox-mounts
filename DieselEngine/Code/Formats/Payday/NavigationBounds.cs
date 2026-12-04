namespace Diesel;

/// <summary>Playable extents from PDTH's saved navigation rooms, not distant staging geometry.</summary>
static class PaydayNavigationBounds
{
	public static BBox? Read( BundleDatabase database, ScriptTable world, string directory )
	{
		if ( world.Table( "ai_nav_graphs" )?.Text( "file" ) is not { } file
			|| database.Find( "nav_data", directory + file ) is not { } bytes ) return null;
		var data = ScriptData.Read( bytes );
		float[] Values( string key )
		{
			var values = data.Table( key )?.Values.OfType<float>().ToArray() ?? [];
			if ( values.Length == 0 || values.Any( v => !float.IsFinite( v ) ) )
				throw new InvalidDataException( $"Invalid navigation room data: {key}" );
			return values;
		}
		// Saved XY borders use a 25 cm grid; heights are already centimetres.
		var xn = Values( "room_borders_x_neg" ); var xp = Values( "room_borders_x_pos" );
		var yn = Values( "room_borders_y_neg" ); var yp = Values( "room_borders_y_pos" );
		var heights = new[] { "room_heights_xn_yn", "room_heights_xn_yp", "room_heights_xp_yn", "room_heights_xp_yp" }.Select( Values ).ToArray();
		if ( xp.Length != xn.Length || yn.Length != xn.Length || yp.Length != xn.Length || heights.Any( h => h.Length != xn.Length ) )
			throw new InvalidDataException( "Inconsistent navigation room arrays." );
		var min = Coordinates.Position( new Vector3( xn.Min() * 25, yn.Min() * 25, heights.Min( h => h.Min() ) ) );
		var max = Coordinates.Position( new Vector3( xp.Max() * 25, yp.Max() * 25, heights.Max( h => h.Max() ) ) );
		return BBox.FromPoints( new[] { min, max } );
	}
}
