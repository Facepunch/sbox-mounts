using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace CreationEngine;

/// <summary>
/// Draws the solid parts of fixtures that have the same material with one draw call for all of them. They're still culled
/// one by one. It takes on the fixtures of a whole scene, unless it's given them.
/// </summary>
/// <remarks>
/// The engine already draws copies of a mesh together, wherever they are. This is only faster than that by having each
/// material once, so there's one of these for everything that's loaded, rather than for each cell.
/// </remarks>
[Title( "Creation Engine Aggregates" )]
[Category( "Creation Engine" )]
[Icon( "dynamic_feed" )]
[Hide]
public sealed class CreationAggregates : Component, Component.ExecuteInEditor
{
	const GameObjectFlags LocalFlags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked | GameObjectFlags.Hidden;

	/// <summary>How long can be spent on building in each frame of a scene that's open in the editor, in milliseconds.</summary>
	const float EditorBudget = 20;

	/// <summary>How long can be spent on leaving out what's gone in each frame, in milliseconds.</summary>
	const float CleanupBudget = 1;

	/// <summary>
	/// A shape of a fixture.
	/// </summary>
	internal readonly record struct Part( CreationFixture Fixture, ModelLoader.Shape Shape )
	{
		public AggregateFragmentInfo Place( Transform origin )
		{
			// There's nothing to see of what has no size.
			var place = Fixture.IsValid() && Fixture.Active ? Fixture.WorldTransform : new Transform( origin.Position, Rotation.Identity, 0 );
			return new AggregateFragmentInfo( Shape.Bounds ) { LocalTransform = origin.ToLocal( place ) };
		}
	}

	/// <summary>
	/// Everything that has a material.
	/// </summary>
	internal sealed class Group
	{
		public required Material Material { get; init; }
		public List<Part> Parts { get; } = [];
		public List<Aggregate> Aggregates { get; } = [];
	}

	/// <summary>
	/// Parts of fixtures that are drawn together.
	/// </summary>
	internal sealed class Aggregate
	{
		public required CreationAggregates Owner { get; init; }
		public required Group Group { get; init; }
		public required AggregateRenderer Renderer { get; init; }
		public required IReadOnlyList<Part> Parts { get; init; }

		/// <summary>Something has become of one of the fixtures.</summary>
		public void Refresh() => Owner.stale.Add( this );

		/// <summary>Draw everything where it is now.</summary>
		public void Place()
		{
			if ( !Renderer.IsValid() )
				return;

			var origin = Renderer.WorldTransform;
			Renderer.Enabled = false;
			Renderer.Fragments = Parts.Select( x => x.Place( origin ) ).ToList();
			Renderer.Enabled = true;
		}

		public void Remove()
		{
			foreach ( var part in Parts )
				part.Fixture?.RemoveAggregate( this );
			if ( Renderer.IsValid() )
				Renderer.GameObject.DestroyImmediate();
		}
	}

	/// <summary>Whether it's for all the fixtures of the scene.</summary>
	[Property] public bool IsForScene { get; set; }

	/// <summary>Whether it has yet to build what it's for.</summary>
	internal bool IsPending => IsForScene && Active && !isDone;

	bool isTaking, isDone;

	// What's read has to be kept until it's all been added.
	ModelLoader.Contents[] kept = [];

	readonly Dictionary<Material, Group> groups = [];

	// What has had fixtures added to it since it was last built, and what some are gone from.
	readonly HashSet<Group> changed = [], shrunk = [];

	// What has fixtures that something has become of.
	readonly HashSet<Aggregate> stale = [];
	readonly ConditionalWeakTable<ModelLoader.Shape, Material> materials = new();

	/// <summary>Have a fixture drawn along with others, once that's been built.</summary>
	/// <param name="fixture">The fixture.</param>
	/// <param name="loader">What loads its model.</param>
	internal void Add( CreationFixture fixture, ModelLoader loader )
	{
		fixture.Owner = this;
		foreach ( var shape in loader.Read().Shapes )
		{
			if ( !shape.Surface.IsSolid || shape.Indices.Length == 0 )
				continue;
			if ( !materials.TryGetValue( shape, out var material ) )
				materials.Add( shape, material = loader.MaterialFor( shape.Surface ) );
			if ( !groups.TryGetValue( material, out var group ) )
				groups[material] = group = new Group { Material = material };
			group.Parts.Add( new Part( fixture, shape ) );
			changed.Add( group );
		}
	}

	/// <summary>Build some of what has changed. Gives back whether there was anything to.</summary>
	internal bool BuildNext()
	{
		if ( changed.Count == 0 )
			return false;

		Build( changed.First() );
		return true;
	}

	void Build( Group group )
	{
		changed.Remove( group );
		shrunk.Remove( group );
		var old = group.Aggregates.ToArray();
		group.Aggregates.Clear();
		group.Parts.RemoveAll( x => !x.Fixture.IsValid() );
		if ( group.Parts.Count > 0 )
		{
			// What's drawn together had better be close together.
			var size = BBox.FromPoints( group.Parts.Select( x => x.Fixture.WorldPosition ) ).Size;
			var sorted = group.Parts.OrderBy( x => size.x > size.y ? x.Fixture.WorldPosition.x : x.Fixture.WorldPosition.y );
			foreach ( var parts in sorted.Chunk( AggregateRenderer.MaxFragments ) )
				group.Aggregates.Add( Build( group, parts ) );
		}
		else
		{
			groups.Remove( group.Material );
		}

		foreach ( var aggregate in old )
			aggregate.Remove();
	}

	Aggregate Build( Group group, Part[] parts )
	{
		using var scope = Scene.Push();
		var go = new GameObject( GameObject, true, "Aggregate" ) { Flags = LocalFlags, IsStatic = true };
		var renderer = go.AddComponent<AggregateRenderer>( false );
		renderer.Model = BuildModel( group.Material, parts );

		var aggregate = new Aggregate { Owner = this, Group = group, Renderer = renderer, Parts = parts };
		aggregate.Place();
		foreach ( var part in parts )
			part.Fixture.AddAggregate( aggregate );
		return aggregate;
	}

	/// <summary>
	/// A single mesh that has a draw call for each of its parts. Those that are the same share what they draw.
	/// </summary>
	static Model BuildModel( Material material, IReadOnlyList<Part> parts )
	{
		var shapes = parts.Select( x => x.Shape ).Distinct().ToArray();
		var vertices = new ModelLoader.Vertex[shapes.Sum( x => x.Vertices.Length )];
		var indices = new int[shapes.Sum( x => x.Indices.Length )];
		var starts = new Dictionary<ModelLoader.Shape, (int Vertex, int Index)>();
		var (vertex, index) = (0, 0);
		foreach ( var shape in shapes )
		{
			starts[shape] = (vertex, index);
			shape.Vertices.CopyTo( vertices, vertex );
			shape.Indices.CopyTo( indices, index );
			vertex += shape.Vertices.Length;
			index += shape.Indices.Length;
		}

		var mesh = new Mesh( material ) { Bounds = BBox.FromBoxes( shapes.Select( x => x.Bounds ) ) };
		mesh.CreateVertexBuffer<ModelLoader.Vertex>( vertices.Length, vertices );
		mesh.CreateIndexBuffer( indices.Length, indices );
		for ( int i = 0; i < parts.Count; i++ )
		{
			var shape = parts[i].Shape;
			var start = starts[shape];
			if ( i > 0 )
			{
				mesh.AddSubMesh( material, start.Index, shape.Indices.Length, start.Vertex, shape.Vertices.Length );
				continue;
			}

			// Meshes come with one.
			mesh.SetVertexRange( start.Vertex, shape.Vertices.Length );
			mesh.SetIndexRange( start.Index, shape.Indices.Length );
		}

		var model = Model.Builder.AddMesh( mesh ).Create();
		Dependencies.Keep( model, [material] );
		return model;
	}

	protected override async Task OnLoad()
	{
		if ( IsForScene && Active && !Scene.IsEditor )
			await TakeScene( float.MaxValue );
	}

	protected override void OnUpdate()
	{
		if ( IsPending && Scene.IsEditor )
			_ = TakeScene( EditorBudget );
		Refresh();
	}

	/// <summary>
	/// Go along with what has become of fixtures. Those that are gone go on taking up memory until their group is built again.
	/// </summary>
	void Refresh()
	{
		foreach ( var aggregate in stale )
		{
			if ( !aggregate.Group.Aggregates.Contains( aggregate ) )
				continue;

			int left = aggregate.Parts.Count( x => x.Fixture.IsValid() );
			if ( left < aggregate.Parts.Count )
				shrunk.Add( aggregate.Group );
			if ( left > 0 )
			{
				aggregate.Place();
				continue;
			}
			aggregate.Group.Aggregates.Remove( aggregate );
			aggregate.Remove();
		}
		stale.Clear();

		// What's being added is likely to take care of some of it.
		if ( changed.Count > 0 || shrunk.Count == 0 )
			return;
		var time = Stopwatch.StartNew();
		while ( shrunk.Count > 0 && time.Elapsed.TotalMilliseconds < CleanupBudget )
			Build( shrunk.First() );
	}

	/// <summary>Draw all that's in the scene.</summary>
	/// <param name="budget">How long can be spent on building in each frame, in milliseconds.</param>
	async Task TakeScene( float budget )
	{
		if ( isTaking || isDone )
			return;

		isTaking = true;
		try
		{
			var fixtures = Scene.GetAllComponents<CreationFixture>().Where( x => !x.Owner.IsValid() ).ToArray();
			if ( Application.IsDedicatedServer || !Graphics.IsAvailable )
				return;

			var loaders = fixtures.Select( x => (x.Mount, x.Path) ).Distinct().ToDictionary( x => x, x => (Sandbox.Mounting.Directory.Get( x.Mount ) as CreationMount)?.FindModelLoader( x.Path ) );
			kept = await GameTask.RunInThreadAsync( () =>
			{
				var all = loaders.Values.ToArray();
				var read = new ModelLoader.Contents[all.Length];
				Sandbox.Utility.Parallel.For( 0, all.Length, i => read[i] = TryRead( all[i] ) );
				return read;
			} );

			var time = Stopwatch.StartNew();
			foreach ( var fixture in fixtures )
			{
				if ( fixture.IsValid() && loaders[(fixture.Mount, fixture.Path)] is { } loader && TryRead( loader ) is not null )
					Add( fixture, loader );
			}
			while ( IsValid && BuildNext() )
			{
				if ( time.Elapsed.TotalMilliseconds < budget )
					continue;
				await GameTask.Yield();
				time.Restart();
			}
		}
		finally
		{
			kept = [];
			isTaking = false;
			isDone = true;
		}
	}

	/// <summary>What a model is made out of, or null if it can't be read.</summary>
	static ModelLoader.Contents TryRead( ModelLoader loader )
	{
		try
		{
			return loader?.Read();
		}
		catch ( Exception ex ) when ( ex is InvalidDataException or EndOfStreamException or ObjectDisposedException )
		{
			return null;
		}
	}
}
