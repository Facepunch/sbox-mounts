using CreationEngine.Formats;

namespace CreationEngine;

public sealed partial class CreationWorld
{
	/// <summary>How deep water can be, in inches.</summary>
	const float WaterDepth = 8192;

	/// <summary>How much of the fog has built up over the distance that the engine's fog has, which never quite ends.</summary>
	const float FogAttenuation = 0.632f;

	/// <summary>What can be swum in. It's only drawn by what's in <see cref="surfaces"/>.</summary>
	readonly List<WaterBody> waters = [];
	readonly List<CreationWater> surfaces = [];
	readonly Dictionary<uint, Material> waterMaterials = [];
	bool isWaterStale;

	void UpdateWater()
	{
		HideBodies();
		if ( !isWaterStale )
			return;
		isWaterStale = false;

		int usedBodies = 0, usedSurfaces = 0;
		using var scope = Scene.Push();
		var groups = cells.Values.Where( IsUnderWater ).GroupBy( x => x.Water.Value );
		foreach ( var group in groups )
		{
			var parts = MergeCells( group.Select( x => x.Index ).ToHashSet() ).ToArray();
			foreach ( var (min, max) in parts )
				SetWater( usedBodies++, group.Key.Height, group.Key.Form, min, max );
			if ( !Application.IsDedicatedServer && Graphics.IsAvailable )
				SetSurface( usedSurfaces++, group.Key.Height, group.Key.Form, parts );
		}

		foreach ( var water in waters.Skip( usedBodies ) )
			water.GameObject.Enabled = false;
		foreach ( var surface in surfaces.Skip( usedSurfaces ) )
			surface.GameObject.Enabled = false;
		HideBodies();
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

	/// <summary>The middle of a rectangle of cells, and its size.</summary>
	static (Vector3 Center, Vector3 Size) SpanOf( CellIndex min, CellIndex max )
	{
		var size = new Vector3( (max.X - min.X + 1) * CellIndex.Size, (max.Y - min.Y + 1) * CellIndex.Size, 0 );
		return (min.Origin + size / 2, size);
	}

	void SetWater( int place, float height, uint form, CellIndex min, CellIndex max )
	{
		if ( place == waters.Count )
		{
			var go = new GameObject( GameObject, false, "Water" ) { Flags = LocalFlags };
			var added = go.AddComponent<WaterBody>();
			// The game only has its fog.
			(added.UnderwaterColorGrade, added.UnderwaterVignette) = (0, 0);
			waters.Add( added );
		}

		var (center, size) = SpanOf( min, max );
		var water = waters[place];
		water.GameObject.WorldTransform = new Transform( host.Units.ToPosition( center.WithZ( height ) ) );
		// East is the scene's right.
		water.Size = new Vector2( size.y, size.x ) * scale;
		water.Depth = WaterDepth;

		if ( host.LoadOrder.Waters.TryGetValue( form, out var look ) )
		{
			if ( !waterMaterials.TryGetValue( form, out var material ) )
				waterMaterials[form] = material = WorldMaterials.CreateWaterBody( look );
			if ( water.Material != material )
				water.Material = material;

			var fog = look.UnderwaterFog;
			water.UnderwaterFogAttenuationDistance = (fog.x + (fog.y - fog.x) * FogAttenuation) * scale;
			water.UnderwaterFogMaximumOpacity = fog.z;
		}
		water.GameObject.Enabled = true;
	}

	/// <summary>
	/// All water of a height and form is one surface.
	/// </summary>
	void SetSurface( int place, float height, uint form, IReadOnlyList<(CellIndex Min, CellIndex Max)> parts )
	{
		if ( place == surfaces.Count )
		{
			var go = new GameObject( GameObject, false, "Water surface" ) { Flags = LocalFlags };
			go.Tags.Add( WaterBody.SurfaceTag );
			go.AddComponent<ModelRenderer>();
			surfaces.Add( go.AddComponent<CreationWater>() );
		}

		var surface = surfaces[place];
		var renderer = surface.GetComponent<ModelRenderer>( true );
		var origin = parts[0].Min.Origin.WithZ( height );
		var vertices = new List<SimpleVertex>( parts.Count * 4 );
		var indices = new List<int>( parts.Count * 6 );
		foreach ( var (min, max) in parts )
		{
			var (center, size) = SpanOf( min, max );
			int first = vertices.Count;
			for ( int corner = 0; corner < 4; corner++ )
			{
				var offset = new Vector3( (corner & 1) != 0 ? 0.5f : -0.5f, (corner & 2) != 0 ? 0.5f : -0.5f, 0 ) * size;
				vertices.Add( new SimpleVertex( host.Units.ToPosition( (center + offset).WithZ( height ) - origin ), Vector3.Up, Vector3.Forward, default ) );
			}
			indices.AddRange( [first, first + 1, first + 3, first, first + 3, first + 2] );
		}

		var material = host.MaterialFor( WorldMaterials.DescribeWater() );
		var mesh = new Mesh( material ) { Bounds = BBox.FromPoints( vertices.Select( x => x.position ) ).Grow( 1 ) };
		mesh.CreateVertexBuffer<SimpleVertex>( vertices.Count, vertices );
		mesh.CreateIndexBuffer( indices.Count, indices );
		var model = Model.Builder.WithName( $"{Mount}/{World}/water/{place}" ).AddMesh( mesh ).Create();
		Dependencies.Keep( model, [material] );

		surface.GameObject.WorldTransform = new Transform( host.Units.ToPosition( origin ) );
		renderer.Model = model;
		(surface.Mount, surface.Form, surface.Renderer) = (Mount, form, renderer);
		surface.GameObject.Enabled = true;
		surface.Refresh();
	}

	/// <summary>
	/// The engine makes a surface for each body, which can't be turned off.
	/// </summary>
	void HideBodies()
	{
		foreach ( var water in waters )
		{
			foreach ( var part in water.GameObject.Children )
			{
				if ( part.Tags.Has( WaterBody.SurfaceTag ) && part.GetComponent<ModelRenderer>() is { } renderer )
					renderer.Enabled = false;
			}
		}
	}

	void CloseWater()
	{
		foreach ( var water in waters.Where( x => x.IsValid() ) )
			water.GameObject.Destroy();
		foreach ( var surface in surfaces.Where( x => x.IsValid() ) )
			surface.GameObject.Destroy();
		waters.Clear();
		surfaces.Clear();
		waterMaterials.Clear();
	}
}
