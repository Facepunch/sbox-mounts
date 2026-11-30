using CreationEngine.Formats;

namespace CreationEngine;

public sealed partial class CreationWorld
{
	/// <summary>How deep water can be, in inches.</summary>
	const float WaterDepth = 8192;

	readonly List<WaterBody> waters = [];
	readonly Dictionary<uint, Material> waterMaterials = [];
	bool isWaterStale;

	/// <summary>
	/// Each body of water costs a capture of what's behind it, so cells with the same water share one where possible.
	/// </summary>
	void UpdateWater()
	{
		if ( !isWaterStale )
			return;
		isWaterStale = false;

		int used = 0;
		using var scope = Scene.Push();
		var groups = cells.Values.Where( IsUnderWater ).GroupBy( x => x.Water.Value );
		foreach ( var group in groups )
		{
			foreach ( var (min, max) in MergeCells( group.Select( x => x.Index ).ToHashSet() ) )
				SetWater( used++, group.Key.Height, group.Key.Form, min, max );
		}

		for ( int i = used; i < waters.Count; i++ )
			waters[i].GameObject.Enabled = false;
	}

	/// <summary>Whether a cell's water could be seen.</summary>
	static bool IsUnderWater( LoadedCell cell ) => cell.IsDone && cell.Water is { } water && cell.Land is { } land && land.Land.Heights.Min() < water.Height;

	/// <summary>Rectangles of cells that cover all of some, and no others.</summary>
	static IEnumerable<(CellIndex Min, CellIndex Max)> MergeCells( HashSet<CellIndex> left )
	{
		while ( left.Count > 0 )
		{
			var min = left.OrderBy( x => x.Y ).ThenBy( x => x.X ).First();
			var max = min;
			while ( left.Contains( new CellIndex( max.X + 1, min.Y ) ) )
				max = max with { X = max.X + 1 };
			while ( Enumerable.Range( min.X, max.X - min.X + 1 ).All( x => left.Contains( new CellIndex( x, max.Y + 1 ) ) ) )
				max = max with { Y = max.Y + 1 };

			for ( int x = min.X; x <= max.X; x++ )
			{
				for ( int y = min.Y; y <= max.Y; y++ )
					left.Remove( new CellIndex( x, y ) );
			}
			yield return (min, max);
		}
	}

	void SetWater( int place, float height, uint form, CellIndex min, CellIndex max )
	{
		if ( place == waters.Count )
		{
			var go = new GameObject( GameObject, false, "Water" ) { Flags = LocalFlags };
			waters.Add( go.AddComponent<WaterBody>() );
		}

		var size = new Vector3( (max.X - min.X + 1) * CellIndex.Size, (max.Y - min.Y + 1) * CellIndex.Size, 0 );
		var water = waters[place];
		water.GameObject.WorldTransform = new Transform( host.Units.ToPosition( (min.Origin + size / 2).WithZ( height ) ) );
		// East is the scene's right.
		water.Size = new Vector2( size.y, size.x ) * scale;
		water.Depth = WaterDepth;

		if ( !waterMaterials.TryGetValue( form, out var material ) && host.LoadOrder.Waters.TryGetValue( form, out var look ) )
			waterMaterials[form] = material = WorldMaterials.CreateWaterBody( host.Units, look );
		if ( material is not null && water.Material != material )
			water.Material = material;
		water.GameObject.Enabled = true;
	}

	void CloseWater()
	{
		foreach ( var water in waters.Where( x => x.IsValid() ) )
			water.GameObject.Destroy();
		waters.Clear();
		waterMaterials.Clear();
	}
}
