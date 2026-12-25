using System.Diagnostics;
using CallOfDuty.Formats;

namespace CallOfDuty;

// Putting up what was read
public sealed partial class MapFiller
{
	/// <summary>The game's air hides everything at the end of its fog. The engine's gets there more slowly.</summary>
	const float FogCurve = 1;
	/// <summary>How far from where players start others can find their way.</summary>
	const float WalkMargin = 5000, WalkHeight = 2000;

	async Task Build( GameMount game, Plan plan )
	{
		var clock = Stopwatch.StartNew();
		async Task<bool> Rest()
		{
			if ( clock.ElapsedMilliseconds > BuildTime )
			{
				await GameTask.DelayRealtime( 1 );
				clock.Restart();
			}
			return this.IsValid();
		}

		if ( plan.Sky is not null ) ShowSky( plan.Sky );
		// The sun is on the walls already
		foreach ( var sun in Scene.GetAllComponents<DirectionalLight>().Where( IsOurs ).ToArray() ) sun.Enabled = false;
		foreach ( var ambient in Scene.GetAllComponents<AmbientLight>().Where( IsOurs ).ToArray() ) ambient.Enabled = false;
		// The sky would shine on everything too, even indoors
		foreach ( var sky in Scene.GetAllComponents<SkyBox2D>().Where( IsOurs ).ToArray() ) sky.SkyIndirectLighting = false;
		ShowFog( plan.Facts );
		Child( GameObject, "Colors", global::Transform.Zero ).AddComponent<MapColors>();

		// First somewhere to stand
		var root = Child( GameObject, "Level", global::Transform.Zero );
		plan.Light.PutUp( ( name, at ) => Child( root, name, at ) );
		foreach ( var start in plan.Starts.GetValueOrDefault( "mp_deathmatch_spawn" ) ?? [] ) Child( root, "Start", start.WithPosition( start.Position + Vector3.Up ) ).AddComponent<SpawnPoint>();
		// Some have scenery for miles, and finding ways through all of that would take ages
		if ( plan.Starts.Values.SelectMany( x => x ).Select( x => x.Position ).ToArray() is { Length: > 0 } starts )
		{
			var margin = new Vector3( WalkMargin, WalkMargin, WalkHeight );
			var area = BBox.FromPoints( starts );
			(Scene.NavMesh.CustomBounds, Scene.NavMesh.Bounds) = (true, new BBox( area.Mins - margin, area.Maxs + margin ));
		}
		int number = 0;
		foreach ( var solid in plan.Solids )
		{
			var wall = Child( root, "Ground", global::Transform.Zero );
			wall.Tags.Add( GroundTag + solid.Ground );
			wall.Tags.Add( LevelTag );
			var builder = Model.Builder.WithName( $"mount://{GameMount.Id}/maps/{Map}/ground_{number++}.vmdl" );
			builder.AddCollisionMesh( solid.Points, solid.Triangles );
			builder.AddTraceMesh( solid.Points, solid.Triangles );
			AddCollider( wall, builder );
			if ( !await Rest() ) return;
		}
		foreach ( var group in plan.Blocks.GroupBy( x => (Place: CellOf( x.Corners[0].ToVector() ), x.Clip, x.Ladder) ) )
		{
			var wall = Child( root, "Clip", global::Transform.Zero );
			if ( group.Key.Clip ) wall.Tags.Add( ClipTag );
			if ( group.Key.Ladder ) wall.Tags.Add( "ladder" );
			var builder = Model.Builder.WithName( $"mount://{GameMount.Id}/maps/{Map}/clip_{number++}.vmdl" );
			foreach ( var block in group ) builder.AddCollisionHull( block.Corners.Select( x => x.ToVector() ).ToList() );
			AddCollider( wall, builder );
			if ( !await Rest() ) return;
		}
		foreach ( var cell in plan.Cells )
		{
			var builder = Model.Builder.WithName( $"mount://{GameMount.Id}/maps/{Map}/level_{number++}.vmdl" );
			foreach ( var part in cell.Parts ) builder.AddMesh( part.Piece.ToMesh( plan.Light.For( _paints, part.Piece.Look, part.Sheet, part.Band ) ) );
			Show( Child( root, "Level", new Transform( cell.At ) ), builder );
			if ( !await Rest() ) return;
		}

		var models = new Dictionary<(string, bool), Model>();
		foreach ( var prop in plan.Props )
		{
			if ( !plan.Shapes.TryGetValue( prop.Model, out var pieces ) ) continue;
			if ( !models.TryGetValue( (prop.Model, prop.Bumps), out var model ) )
			{
				var builder = Model.Builder.WithName( $"mount://{GameMount.Id}/maps/{Map}/{prop.Model}{(prop.Bumps ? "_solid" : "")}.vmdl" );
				foreach ( var piece in pieces ) builder.AddMesh( piece.ToMesh( _paints ) );
				var (points, triangles) = Shapes.Join( pieces );
				if ( prop.Bumps )
				{
					builder.AddCollisionMesh( points, triangles );
					builder.AddTraceMesh( points, triangles );
				}
				_models.Add( models[(prop.Model, prop.Bumps)] = model = builder.Create() );
			}
			var place = Child( root, prop.Model, prop.At );
			place.AddComponent<ModelRenderer>().Model = model;
			if ( prop.Bumps )
			{
				var collider = place.AddComponent<ModelCollider>();
				collider.Model = model;
				collider.Static = true;
				if ( OfWhat( pieces ) is { } ground ) place.Tags.Add( GroundTag + ground );
			}
			if ( !await Rest() ) return;
		}
		foreach ( var (blocks, mines) in plan.Hurts )
		{
			var area = Child( root, mines ? "Minefield" : "Deadly", global::Transform.Zero ).AddComponent<DeadlyArea>();
			(area.Blocks, area.Mines) = (blocks, mines);
			// Soldiers know better than to go there
			foreach ( var box in blocks.SelectMany( x => x.Boxes() ) )
			{
				var keepOut = area.AddComponent<NavMeshArea>( false );
				keepOut.IsBlocker = true;
				keepOut.SceneVolume = new Sandbox.Volumes.SceneVolume { Type = Sandbox.Volumes.SceneVolume.VolumeTypes.Box, Box = box };
				keepOut.Enabled = true;
			}
		}

		if ( Application.IsDedicatedServer ) return;
		foreach ( var (effect, at, way, delay) in plan.Facts.Script.Effects ) EffectSystem.PlayScenery( Scene, effect, new Transform( at.ToVector(), Rotation.LookAt( way.ToVector() ) ), delay );
		if ( game.Sounds is not { } sounds ) return;
		if ( sounds.PlayFlat( plan.Facts.Script.Ambience ) is { } air ) _sounds.Add( air );
		foreach ( var (sound, at) in plan.Facts.Script.Sounds )
			if ( sounds.PlayAt( sound, at.ToVector() ) is { } handle ) _sounds.Add( handle );
	}

	bool IsOurs( Component thing ) => thing.GameObject.Root == GameObject.Root;

	/// <summary>What a prop is made of, from what its pictures are called.</summary>
	static string OfWhat( ModelPiece[] pieces )
	{
		var name = pieces.MaxBy( x => x.Indices.Length ).Look;
		var last = name[(name.LastIndexOf( '/' ) + 1)..];
		var kind = last.Contains( '@' ) ? last[..last.IndexOf( '@' )] : "";
		return WorldMaterial.Grounds.FirstOrDefault( x => kind.Contains( x, StringComparison.OrdinalIgnoreCase ) );
	}

	void ShowFog( MapFacts facts )
	{
		if ( facts.Script.Fog is not { } air || Scene.GetAllComponents<GradientFog>().FirstOrDefault( IsOurs ) is not { } fog ) return;
		fog.Color = Places.Linear( air.Color );
		fog.StartDistance = air.Start;
		fog.EndDistance = air.End;
		fog.FalloffExponent = FogCurve;
		// Everywhere, however high
		fog.WorldPosition = Vector3.Up * 20000;
		fog.Height = 100;
		fog.Enabled = true;
	}

	/// <summary>Put up the map's own sky in place of the one that was there while it loaded.</summary>
	void ShowSky( Pixels[] sides )
	{
		if ( Scene.GetAllComponents<SkyBox2D>().FirstOrDefault( IsOurs ) is not { } sky ) return;
		int size = sides[0].Width;
		_sky = Texture.CreateCube( size, size, ImageFormat.RGBA8888 ).WithName( $"{Map}_sky" ).WithData( sides.SelectMany( x => x.Data ).ToArray() ).Finish();
		var material = Material.Create( $"mount://{GameMount.Id}/maps/{Map}/sky.vmat", "shaders/sky.shader", false );
		material.SetFeature( "F_TEXTURE_FORMAT2", SkyFormat );
		material.Set( "g_tSkyTexture", _sky );
		sky.SkyMaterial = material;
		sky.Tint = Color.White;
	}

	static GameObject Child( GameObject parent, string name, Transform at )
	{
		// Everyone reads the map from their own copy of the game
		var child = new GameObject( parent, true, name ) { NetworkMode = NetworkMode.Never, WorldTransform = at };
		child.Flags |= GameObjectFlags.NotSaved;
		child.Tags.Add( "world" );
		return child;
	}

	void Show( GameObject on, ModelBuilder builder )
	{
		var model = builder.Create();
		_models.Add( model );
		on.AddComponent<ModelRenderer>().Model = model;
	}

	void AddCollider( GameObject on, ModelBuilder builder )
	{
		var model = builder.Create();
		_models.Add( model );
		var collider = on.AddComponent<ModelCollider>();
		collider.Model = model;
		collider.Static = true;
	}
}
