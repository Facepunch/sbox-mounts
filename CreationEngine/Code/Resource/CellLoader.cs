using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Builds a scene from what's placed in an interior cell. Games add their lighting, and whatever else they have.
/// </summary>
public abstract class CellLoader( LoadOrder plugins, InteriorCell cell ) : SceneLoader<CreationMount>
{
	protected InteriorCell Cell => cell;

	/// <summary>Add what isn't placed in the cell, such as its ambient light.</summary>
	/// <param name="contents">The bounds of everything in the cell.</param>
	protected abstract void AddSurroundings( IReadOnlyList<BBox> contents );

	protected override void BuildScene()
	{
		var builder = Host.CreateCellBuilder();
		var contents = plugins.ReadContents( cell );
		foreach ( var reference in contents.References )
			builder.Add( builder.Resolve( reference ) );

		if ( CreationFixture.AreMerged )
			new GameObject( true, "Aggregates" ).AddComponent<CreationAggregates>().IsForScene = true;

		AddSurroundings( builder.Bounds );

		foreach ( var placement in FindSpawns( contents ).Distinct() )
		{
			var go = new GameObject( true, "Spawn Point" );
			builder.Place( go, placement );
			go.AddComponent<SpawnPoint>();
		}
	}

	/// <summary>
	/// Where the console would put the player, or else where the doors into the cell do.
	/// </summary>
	IEnumerable<Placement> FindSpawns( CellContents contents )
	{
		var markers = plugins.FindMarkers( contents, LoadOrder.ConsoleMarker ).ToArray();
		if ( markers.Length > 0 )
			return markers;

		var arrivals = contents.Doors.Where( plugins.Arrivals.ContainsKey ).Select( x => plugins.Arrivals[x] ).ToArray();
		return arrivals.Length > 0 ? arrivals : plugins.FindMarkers( contents, LoadOrder.HeadingMarker );
	}
}
