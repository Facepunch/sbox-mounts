using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Builds a scene that loads a worldspace's cells as they're needed.
/// </summary>
public sealed class WorldLoader( LoadOrder plugins, Worldspace world ) : SceneLoader<CreationMount>
{
	/// <summary>How far from the first spawn point others can be, in cells, so that players start out together.</summary>
	const int SpawnRadius = 1;

	protected override void BuildScene()
	{
		var streamer = new GameObject( true, "World" ).AddComponent<CreationWorld>( false );
		(streamer.Mount, streamer.World) = (Host.Ident, world.EditorId);
		streamer.Enabled = true;

		Host.AddWorldSurroundings( world );

		var spawns = FindSpawns();
		foreach ( var placement in spawns.Where( x => CellIndex.At( x.Position ).DistanceTo( CellIndex.At( spawns[0].Position ) ) <= SpawnRadius ).Distinct() )
		{
			var go = new GameObject( true, "Spawn Point" );
			go.WorldPosition = Host.Units.ToPosition( placement.Position );
			go.WorldRotation = Units.ToRotation( placement.Rotation.WithX( 0 ).WithY( 0 ) );
			go.AddComponent<SpawnPoint>();
		}
	}

	/// <summary>
	/// Where the console would put the player, or where the doors into the worldspace do, or anywhere at all.
	/// </summary>
	IReadOnlyList<Placement> FindSpawns()
	{
		var index = plugins.OpenWorld( world );
		var persistent = index.ReadPersistent();

		// Console markers are named after the cell that they're in.
		var markers = plugins.FindMarkers( persistent, LoadOrder.ConsoleMarker ).ToList();
		if ( Host.StartCellOf( world.EditorId ) is { } name && index.Cells.Values.FirstOrDefault( x => x.EditorId == name ) is { Index: { } start } )
		{
			var cells = from x in Enumerable.Range( -SpawnRadius, SpawnRadius * 2 + 1 ) from y in Enumerable.Range( -SpawnRadius, SpawnRadius * 2 + 1 ) select new CellIndex( start.X + x, start.Y + y );
			var near = cells.SelectMany( x => plugins.FindMarkers( index.ReadContents( x ), LoadOrder.ConsoleMarker ) ).OrderBy( x => CellIndex.At( x.Position ).DistanceTo( start ) ).ToArray();
			if ( near.Length > 0 )
				return near;
		}
		if ( markers.Count > 0 )
			return markers;

		var arrivals = persistent.Doors.Where( plugins.Arrivals.ContainsKey ).Select( x => plugins.Arrivals[x] ).Where( IsHere ).ToArray();
		if ( arrivals.Length > 0 )
			return arrivals;

		var headings = plugins.FindMarkers( persistent, LoadOrder.HeadingMarker ).ToArray();
		if ( headings.Length > 0 )
			return headings;

		// Whatever is there is most likely to be next to some ground.
		var first = index.Cells.Keys.OrderBy( x => Math.Abs( x.X ) + Math.Abs( x.Y ) ).FirstOrDefault( x => plugins.FindLand( world, x ) is not null );
		var land = plugins.FindLand( world, first ) is { } record ? Landscape.Read( record.Plugin, record.Record ) : null;
		const float middle = CellIndex.Size / 2;
		return [new Placement( first.Origin + new Vector3( middle, middle, land?.HeightAt( middle, middle ) ?? 0 ), default )];

		bool IsHere( Placement placement ) => index.Cells.ContainsKey( CellIndex.At( placement.Position ) );
	}
}
