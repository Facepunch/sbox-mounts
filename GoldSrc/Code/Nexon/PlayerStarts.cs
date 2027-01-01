using GoldSrc.Bsp;

namespace GoldSrc.Nexon;

public sealed partial class NexonMount
{
	internal override bool IsPlayerStart( string name ) => name == "playerspawn" || base.IsPlayerStart( name );

	internal override void ConfigurePlayerStarts( List<SpawnPoint> starts, BspFile bsp )
	{
		if ( starts.Count > 0 ) return;

		// Scenario maps use numbered spawn volumes instead of point starts. Prefer
		// the first checkpoint, and keep standalone missions near their equipment.
		var zones = bsp.Entities.Where( e => e.ClassName is "zbstrigger_spawn" or "shelter_team_buyzone" );
		foreach ( var entity in zones.OrderBy( e => e.GetInt( "id" ) ) )
		{
			int index = entity.BrushModelIndex;
			if ( index <= 0 || index >= bsp.Models.Length ) continue;
			var zone = bsp.Models[index];
			var center = (zone.Mins + zone.Maxs) * 0.5f;
			if ( TryStart( center.WithZ( zone.Mins.z + 48 ) ) ) return;
		}

		foreach ( var entity in bsp.Entities )
			if ( entity.ClassName == "armoury_entity" && TryStart( entity.Origin + Vector3.Up * 48 ) ) return;

		bool TryStart( Vector3 origin )
		{
			var floor = bsp.DropToHumanHull( origin, new Vector3( -16, -16, -36 ), false );
			if ( floor is not { } point || point.z >= origin.z ) return false;
			var go = new GameObject( true, "playerspawn" );
			go.WorldPosition = point;
			starts.Add( go.AddComponent<SpawnPoint>() );
			return true;
		}
	}
}
