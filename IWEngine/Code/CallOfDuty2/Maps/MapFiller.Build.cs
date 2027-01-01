using System.Diagnostics;
using IWEngine.CallOfDuty2.Formats;

namespace IWEngine.CallOfDuty2;

// Putting up what was read
public sealed partial class MapFiller
{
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
		foreach ( var sun in Scene.GetAllComponents<DirectionalLight>().Where( IsOurs ).ToArray() )
		{
			sun.WorldRotation = Rotation.LookAt( -plan.Sun.Way );
			sun.LightColor = plan.Sun.Real;
		}
		foreach ( var ambient in Scene.GetAllComponents<AmbientLight>().Where( IsOurs ).ToArray() ) ambient.Enabled = false;
		// The sky would shine on everything too, even indoors
		foreach ( var sky in Scene.GetAllComponents<SkyBox2D>().Where( IsOurs ).ToArray() ) sky.SkyIndirectLighting = false;
		ShowFog( plan.Facts );
		Child( GameObject, "Colors", global::Transform.Zero ).AddComponent<MapColors>();

		// First somewhere to stand
		var root = Child( GameObject, "Level", global::Transform.Zero );
		plan.Light.PutUp( ( name, at ) => Child( root, name, at ) );
		root.AddComponent<ClimbMarks>().Blocks = plan.Climbs;
		foreach ( var start in plan.Starts.GetValueOrDefault( "mp_dm_spawn" ) ?? [] ) Child( root, "Start", start.WithPosition( start.Position + Vector3.Up ) ).AddComponent<SpawnPoint>();
		// Some have scenery for miles, and finding ways through all of that would take ages
		if ( plan.Starts.Values.SelectMany( x => x ).Select( x => x.Position ).ToArray() is { Length: > 0 } starts )
		{
			var margin = new Vector3( WalkMargin, WalkMargin, WalkHeight );
			var area = BBox.FromPoints( starts );
			(Scene.NavMesh.CustomBounds, Scene.NavMesh.Bounds) = (true, new BBox( area.Mins - margin, area.Maxs + margin ));
			BotSoldier.Connect( Scene.NavMesh );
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
			foreach ( var part in cell.Parts ) builder.AddMesh( part.Sheet == NoSheet ? part.Piece.ToMesh( _paints ) : part.Piece.ToMesh( plan.Light.For( _paints, part.Piece.Look, part.Sheet, part.Band ) ) );
			Show( Child( root, "Level", new Transform( cell.At ) ), builder );
			if ( !await Rest() ) return;
		}

		var models = new Dictionary<string, Model>( StringComparer.OrdinalIgnoreCase );
		foreach ( var prop in plan.Props )
		{
			if ( !plan.Shapes.TryGetValue( prop.Model, out var shape ) ) continue;
			if ( !models.TryGetValue( prop.Model, out var model ) )
			{
				var builder = Model.Builder.WithName( $"mount://{GameMount.Id}/maps/{Map}/{prop.Model}.vmdl" );
				foreach ( var piece in shape.Pieces ) builder.AddMesh( piece.ToMesh( _paints ) );
				var points = shape.Walls.SelectMany( x => x.Corners ).Select( x => x.ToVector() ).ToList();
				var triangles = Enumerable.Range( 0, points.Count ).ToList();
				builder.AddCollisionMesh( points, triangles );
				builder.AddTraceMesh( points, triangles );
				_models.Add( models[prop.Model] = model = builder.Create() );
			}
			var place = Child( root, prop.Model, prop.At );
			place.AddComponent<ModelRenderer>().Model = model;
			var collider = place.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = true;
			place.Tags.Add( GroundTag + (WorldMaterial.Grounds.ElementAtOrDefault( shape.Walls.MaxBy( x => x.Corners.Length ).Ground ) ?? "default") );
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
		foreach ( var (effect, at, way, delay) in plan.Facts.Script.Effects ) Effects.PlayScenery( Scene, effect, new Transform( at.ToVector(), Rotation.LookAt( way.ToVector() ) ), delay );
		if ( game.Sounds is not { } sounds ) return;
		if ( sounds.PlayFlat( plan.Facts.Script.Ambience ) is { } air ) _sounds.Add( air );
		foreach ( var (sound, at) in plan.Facts.Script.Sounds )
			if ( sounds.PlayAt( sound, at.ToVector() ) is { } handle ) _sounds.Add( handle );
	}

	bool IsOurs( Component thing ) => thing.GameObject.Root == GameObject.Root;

	void ShowFog( MapFacts facts )
	{
		if ( facts.Script.Fog is not { Density: > 0 } air || Scene.GetAllComponents<Fog>().FirstOrDefault( IsOurs ) is not { } fog ) return;
		fog.Mode = Sandbox.Rendering.FogMode.Exponential;
		fog.Color = PlacesOf.Linear( air.Color );
		// The engine would take the colour of the sky, and add a glare around the sun that the game doesn't have
		fog.ColorSource = FogColorSource.Constant;
		fog.SunLightingEnabled = false;
		fog.StartDistance = 0;
		fog.AttenuationDistance = 1 / air.Density;
		// The game leaves its sky as it is
		fog.SkyAffect = 0;
		fog.HeightEnabled = false;
		fog.Enabled = true;
	}

	SkyBox2D _skyBox;
	Material _skyLook;

	protected override void OnUpdate()
	{
		// The host's can arrive later than the map is done
		if ( _skyBox.IsValid() && _skyBox.SkyMaterial != _skyLook ) _skyBox.SkyMaterial = _skyLook;
	}

	/// <summary>Put up the map's own sky in place of the one that was there while it loaded.</summary>
	void ShowSky( Pixels[] sides )
	{
		if ( Scene.GetAllComponents<SkyBox2D>().FirstOrDefault( IsOurs ) is not { } sky ) return;
		int size = sides[0].Width;
		_sky = Texture.CreateCube( size, size, ImageFormat.RGBA8888 ).WithName( $"{Map}_sky" ).WithData( sides.SelectMany( x => x.Data ).ToArray() ).Finish();
		// Who joins looks for the host's by its name first, and nothing that has the same name works after that
		var material = Material.Create( $"mount://{GameMount.Id}/maps/{Map}/sky_{Guid.NewGuid():N}.vmat", "shaders/sky.shader", false );
		material.SetFeature( "F_TEXTURE_FORMAT2", SkyFormat );
		material.Set( "g_tSkyTexture", _sky );
		(_skyBox, _skyLook) = (sky, material);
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
