using System.Diagnostics;
using CreationEngine.Formats;

namespace CreationEngine;

public sealed partial class CreationWorld
{
	/// <summary>How many chunks can be read at the same time.</summary>
	const int MaxLodReads = 4;

	/// <summary>How much further away trees have to be to be unloaded.</summary>
	const float TreeMargin = 1.1f;

	/// <summary>How close chunks of 8, 16 and 32 cells have to be to be split, in the game's units.</summary>
	[Property, Group( "Distance" )] public Vector3 SplitDistances { get; set; } = new( 35000, 70000, 150000 );

	/// <summary>How close trees have to be to be seen, in the game's units.</summary>
	[Property, Group( "Distance" )] public float TreeDistance { get; set; } = 75000;

	/// <summary>How far cameras see at least, in inches.</summary>
	[Property, Group( "Distance" )] public float ViewDistance { get; set; } = 250000;

	DistantLod lod;
	IReadOnlyDictionary<int, LodTreeType> treeTypes;
	Material treeMaterial;
	readonly List<LodNode> roots = [];
	readonly Dictionary<LodChunk, LodNode> trees = [];
	int lodReads;

	/// <summary>
	/// A chunk that may be shown.
	/// </summary>
	sealed class LodNode( LodChunk chunk )
	{
		public LodChunk Chunk => chunk;
		public LodNode[] Children { get; set; }
		public bool IsRequested { get; set; }
		public LodBuilder Builder { get; set; }
		public bool IsReady { get; set; }
		public List<ModelRenderer> Renderers { get; } = [];
		public GameObject Object { get; set; }
		public int Masks { get; set; } = -1;

		/// <summary>What its water looks like, or null for the default.</summary>
		public WaterForm Water { get; set; }

		public bool IsShown
		{
			get => Object.IsValid() && Object.Enabled;
			set
			{
				if ( !Object.IsValid() || Object.Enabled == value )
					return;
				Object.Enabled = value;
				// Attributes only last for as long as a renderer is enabled.
				Masks = -1;
			}
		}

		public void Unload()
		{
			foreach ( var child in Children ?? [] )
				child.Unload();
			Object?.Destroy();
			(Children, Builder, Object, IsRequested, IsReady) = (null, null, null, false, false);
			Renderers.Clear();
		}
	}

	void OpenLod()
	{
		lod = Application.IsDedicatedServer || !Graphics.IsAvailable ? null : host.FindLod( world );
		if ( lod is null )
			return;

		roots.AddRange( lod.Roots.Where( HasLod ).Select( x => new LodNode( x ) ) );
		if ( host.HasFile( lod.TreeTypesPath ) )
		{
			treeTypes = DistantLod.ReadTreeTypes( host.ReadFile( lod.TreeTypesPath ) );
			treeMaterial = treeTypes.Count > 0 ? WorldMaterials.CreateDistantTrees( host, lod.TreeTexturePath, $"{Mount}/lod/{lod.Name}/trees" ) : null;
		}
	}

	void CloseLod()
	{
		foreach ( var node in roots.Concat( trees.Values ) )
			node.Unload();
		roots.Clear();
		trees.Clear();
		(lod, treeTypes, treeMaterial) = (null, null, null);
	}

	bool HasLod( LodChunk chunk ) => host.HasFile( lod.LandPath( chunk ) ) || host.HasFile( lod.ObjectsPath( chunk ) );

	void UpdateLod()
	{
		if ( lod is null || Camera is not { } camera )
			return;

		if ( !Scene.IsEditor && camera.ZFar < ViewDistance )
			camera.ZFar = ViewDistance;

		var eye = ToGame( camera.WorldPosition );
		var time = Stopwatch.StartNew();
		foreach ( var root in roots.OrderBy( x => DistanceTo( x.Chunk, eye ) ) )
			Update( root, eye, time );
		UpdateTrees( eye, time );
	}

	/// <summary>How far away a chunk is, without its height.</summary>
	static float DistanceTo( LodChunk chunk, Vector3 eye )
	{
		var min = new CellIndex( chunk.X, chunk.Y ).Origin;
		float size = chunk.Level * CellIndex.Size;
		float x = Math.Max( Math.Max( min.x - eye.x, eye.x - min.x - size ), 0 ), y = Math.Max( Math.Max( min.y - eye.y, eye.y - min.y - size ), 0 );
		return MathF.Sqrt( x * x + y * y );
	}

	bool IsSplit( LodChunk chunk, float distance ) => chunk.Level > lod.MinLevel && distance < chunk.Level switch
	{
		<= 8 => SplitDistances.x,
		<= 16 => SplitDistances.y,
		_ => SplitDistances.z
	};

	/// <summary>
	/// Show a chunk, or what it's split into once that's all been loaded.
	/// </summary>
	void Update( LodNode node, Vector3 eye, Stopwatch time )
	{
		if ( IsSplit( node.Chunk, DistanceTo( node.Chunk, eye ) ) )
		{
			node.Children ??= node.Chunk.Children.Where( HasLod ).Select( x => new LodNode( x ) ).ToArray();
			foreach ( var child in node.Children )
				Request( child, time );

			if ( node.Children.Length > 0 && node.Children.All( x => x.IsReady ) )
			{
				node.IsShown = false;
				foreach ( var child in node.Children )
					Update( child, eye, time );
				return;
			}
		}

		Request( node, time );
		if ( !node.IsReady )
		{
			// Until then, whatever was there before goes on being shown.
			foreach ( var child in node.Children ?? [] )
				UpdateMasks( child );
			return;
		}

		node.IsShown = true;
		UpdateMasks( node );
		if ( node.Children is not null && !IsSplit( node.Chunk, DistanceTo( node.Chunk, eye ) ) )
		{
			foreach ( var child in node.Children )
				child.Unload();
			node.Children = null;
		}
	}

	void UpdateTrees( Vector3 eye, Stopwatch time )
	{
		if ( treeMaterial is null )
			return;

		foreach ( var (chunk, node) in trees.Where( x => DistanceTo( x.Key, eye ) > TreeDistance * TreeMargin ).ToArray() )
		{
			node.Unload();
			trees.Remove( chunk );
		}

		int level = lod.MinLevel;
		float size = level * CellIndex.Size;
		int reach = (int)MathF.Ceiling( TreeDistance / size );
		int centerX = Math.Clamp( (int)MathF.Floor( (eye.x / CellIndex.Size - lod.Origin.X) / level ), -reach, lod.Stride / level + reach );
		int centerY = Math.Clamp( (int)MathF.Floor( (eye.y / CellIndex.Size - lod.Origin.Y) / level ), -reach, lod.Stride / level + reach );
		for ( int x = centerX - reach; x <= centerX + reach; x++ )
		{
			for ( int y = centerY - reach; y <= centerY + reach; y++ )
			{
				var chunk = new LodChunk( level, lod.Origin.X + x * level, lod.Origin.Y + y * level );
				if ( trees.ContainsKey( chunk ) || DistanceTo( chunk, eye ) > TreeDistance || !host.HasFile( lod.TreesPath( chunk ) ) )
					continue;
				trees[chunk] = new LodNode( chunk );
			}
		}

		foreach ( var node in trees.Values )
		{
			Request( node, time, treeTypes );
			node.IsShown = true;
			UpdateMasks( node );
		}
	}

	/// <summary>Load a chunk, if it isn't already.</summary>
	void Request( LodNode node, Stopwatch time, IReadOnlyDictionary<int, LodTreeType> types = null )
	{
		if ( node.IsReady )
			return;
		if ( node.Builder is not null && time.Elapsed.TotalMilliseconds < LoadBudget )
			Build( node );
		if ( node.IsRequested || lodReads >= MaxLodReads )
			return;

		node.IsRequested = true;
		_ = Read( node, types );
	}

	async Task Read( LodNode node, IReadOnlyDictionary<int, LodTreeType> types )
	{
		lodReads++;
		try
		{
			var (mount, source) = (host, lod);
			var read = await GameTask.RunInThreadAsync( () => new LodBuilder( mount, source, node.Chunk, types ) );
			if ( node.IsRequested )
				node.Builder = read;
		}
		catch ( Exception ex ) when ( ex is InvalidDataException or EndOfStreamException or ObjectDisposedException )
		{
			Log.Warning( $"{World} {node.Chunk.Suffix} couldn't be read: {ex.Message}" );
			node.IsReady = true;
		}
		finally
		{
			lodReads--;
		}
	}

	void Build( LodNode node )
	{
		var (solid, water) = node.Builder.Build( treeMaterial );
		node.Builder = null;
		node.IsReady = true;
		if ( solid is null && water is null )
			return;

		using var scope = Scene.Push();
		var go = new GameObject( GameObject, false, $"LOD {node.Chunk.Suffix}" ) { Flags = LocalFlags };
		go.WorldTransform = new Transform( host.Units.ToPosition( new CellIndex( node.Chunk.X, node.Chunk.Y ).Origin ) );
		node.Object = go;
		foreach ( var model in new[] { solid, water } )
		{
			if ( model is null )
				continue;
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			node.Renderers.Add( renderer );
		}
		if ( water is not null && host.LoadOrder.Waters.TryGetValue( host.LoadOrder.ResolveParent( world, Worldspace.ParentUse.Water ).LodWater, out var form ) )
			node.Water = form;
	}

	/// <summary>
	/// Leave out the cells of a chunk that are loaded.
	/// </summary>
	void UpdateMasks( LodNode node )
	{
		if ( !node.IsShown )
			return;

		int land = 0, objects = 0;
		if ( LodBuilder.HasCells( node.Chunk ) )
		{
			for ( int x = 0; x < node.Chunk.Level; x++ )
			{
				for ( int y = 0; y < node.Chunk.Level; y++ )
				{
					var at = new CellIndex( node.Chunk.X + x, node.Chunk.Y + y );
					if ( !cells.TryGetValue( at, out var cell ) )
						continue;
					int bit = 1 << LodBuilder.CellBit( node.Chunk, at );
					if ( cell.HasLand && cell.Land is not null ) land |= bit;
					if ( cell.IsDone ) objects |= bit;
				}
			}
		}

		int masks = land << 16 | objects;
		if ( node.Masks == masks )
			return;

		node.Masks = masks;
		foreach ( var renderer in node.Renderers )
		{
			renderer.Attributes.Set( "LoadedLand", (float)land );
			renderer.Attributes.Set( "LoadedObjects", (float)objects );
			renderer.Attributes.Set( "ChunkOrigin", node.Object.WorldPosition );
			renderer.Attributes.Set( "CellSize", CellIndex.Size * scale );
			if ( node.Water is not null )
				WorldMaterials.SetWater( renderer.Attributes, host.Units, node.Water );
		}
	}
}
