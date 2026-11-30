using CreationEngine.Formats;

namespace CreationEngine;

public sealed partial class CreationWorld
{
	/// <summary>
	/// What became of something that the host had in a cell which isn't loaded anymore.
	/// </summary>
	/// <param name="Reference">The reference that placed it.</param>
	/// <param name="Place">Where it is, or null if it's gone.</param>
	/// <param name="IsOpen">Whether it's open, for what opens.</param>
	sealed record Remembered( Reference Reference, Transform? Place, bool IsOpen );

	/// <summary>What the host has placed, by the form IDs of their references.</summary>
	readonly Dictionary<uint, (Reference Reference, GameObject Object)> shared = [];

	readonly Dictionary<uint, Remembered> remembered = [];

	/// <summary>In the editor there's nobody to share with.</summary>
	bool OwnsShared => Scene.IsEditor || Networking.IsHost;

	/// <summary>
	/// What has been moved into a cell from elsewhere comes along with it.
	/// </summary>
	void MoveIn( LoadedCell cell )
	{
		var ids = cell.References.Select( x => x.FormId ).ToHashSet();
		var moved = remembered.Values.Where( x => x.Place is { } place && !ids.Contains( x.Reference.FormId ) && CellAt( place.Position ) == cell.Index ).Select( x => x.Reference );
		cell.References = cell.References.Concat( moved ).ToArray();
	}

	void AddShared( LoadedCell cell )
	{
		if ( !OwnsShared )
			return;

		foreach ( var reference in cell.References )
		{
			if ( shared.ContainsKey( reference.FormId ) )
				continue;
			remembered.TryGetValue( reference.FormId, out var memory );
			if ( memory is not null && (memory.Place is null || CellAt( memory.Place.Value.Position ) != cell.Index) )
				continue;
			if ( builder.Add( reference, CellObjects.Shared ) is not { } added )
				continue;

			if ( memory is not null )
			{
				added.WorldTransform = memory.Place.Value;
				if ( added.GetComponent<CreationDoor>() is { } door )
					door.IsOpen = memory.IsOpen;
				remembered.Remove( reference.FormId );
			}

			shared[reference.FormId] = (reference, added);
			if ( Scene.IsEditor )
				added.Flags |= LocalFlags;
			else if ( Networking.IsActive )
				added.NetworkSpawn();
		}
	}

	/// <summary>
	/// Remove what the host has in a cell, and keep in mind how it was left.
	/// </summary>
	void MoveOut( LoadedCell cell )
	{
		foreach ( var (id, (reference, added)) in shared.ToArray() )
		{
			if ( !added.IsValid() || IsTaken( added ) )
			{
				shared.Remove( id );
				remembered[id] = new Remembered( reference, null, false );
				continue;
			}

			// It may have been moved from or to a cell that's still loaded.
			var at = CellAt( added.WorldPosition );
			if ( at != cell.Index && cells.ContainsKey( at ) )
				continue;

			shared.Remove( id );
			remembered[id] = new Remembered( reference, added.WorldTransform, added.GetComponent<CreationDoor>()?.IsOpen == true );
			added.Destroy();
		}
	}

	/// <summary>Whether something that was placed belongs to somebody now.</summary>
	static bool IsTaken( GameObject added ) => added.Parent is { } parent && parent is not Sandbox.Scene;
}
