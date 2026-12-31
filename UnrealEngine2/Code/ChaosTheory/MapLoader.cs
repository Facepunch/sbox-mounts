using Sandbox;
using Sandbox.Mounting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace UnrealEngine2.ChaosTheory;

internal sealed class MapLoader( string file, string name ) : SceneLoader<GameMount>
{
	internal const float Unit = 0.41f;
	internal static Vector3 Flip( Vector3 v ) => new( v.x, -v.y, v.z );
	internal static Vector3 Convert( Vector3 v ) => Flip( v ) * Unit;

	bool IsVersus => name.StartsWith( "vs_" );
	public override string Title => (name.StartsWith( "vs_ed_" ) ? "Versus Editor " : IsVersus ? "Versus " : "") +
		System.IO.Path.GetFileNameWithoutExtension( file ).Replace( '_', ' ' );

	// The scene camera gives a new editor tab its starting transform.
	// While navigating, use that tab's viewport for the sky.
	internal static CameraComponent View( Scene scene )
	{
		var viewport = scene.IsEditor ? Application.Editor?.Camera : null;
		return viewport.IsValid() && viewport.Scene == scene ? viewport : scene.Camera;
	}

	// A cached SceneFile references the generated BSP and prop models by name.
	// Closing a tab can collect the scene objects before the file unloads.
	readonly List<Model> geometry = [];

	protected override void OnSceneUnloaded() => geometry.Clear();

	protected override void BuildScene()
	{
		using var data = Host.Files.OpenRead( IsVersus ? file : $"Data/Maps/{file}" );
		VersusLoader versus = null;
		Level level;
		if ( IsVersus )
		{
			versus = new VersusLoader( Host, data, file, name.StartsWith( "vs_ed_" ) );
			level = versus.Level;
		}
		else
		{
			if ( data.Length is < 40 or > 64 * 1024 * 1024 ) throw new InvalidDataException( "Invalid level size." );
			var bytes = new byte[(int)data.Length];
			data.ReadExactly( bytes );
			using var stream = new MemoryStream( bytes, writable: false );
			level = new Level( stream, name, name.StartsWith( "ed_" ) );
		}
		var center = level.Starts[0].Position;
		var root = new GameObject( true, Title );
		var shell = WorldLoader.Build( Host, level.World, center, $"{Host.Ident}_{name}_bsp", versus );
		geometry.Add( shell );
		root.AddComponent<ModelRenderer>().Model = shell;
		root.AddComponent<ModelCollider>().Model = shell;

		PlaceMeshes( root, level, center, versus );
		PlaceLights( root, level, center );

		// Resolve the editor view after the scenery's child colliders are enabled.
		var starts = new GameObject( root, true, "Player starts" );
		foreach ( var start in level.Starts )
		{
			var spawn = new GameObject( starts, true, "Player start" );
			spawn.WorldPosition = Convert( start.Position - center );
			spawn.WorldRotation = start.Rotation;
			spawn.AddComponent<SpawnPoint>();
		}

		// Framing the world bounds puts the editor outside the playable area.
		if ( Game.IsEditor )
		{
			var view = new GameObject( starts, true, "Editor view" );
			view.Flags |= GameObjectFlags.EditorOnly;
			view.WorldRotation = level.Starts[0].Rotation;
			view.AddComponent<CameraComponent>().ZFar = 65000;
		}

		starts.AddComponent<SpawnClearance>();
	}

	void PlaceMeshes( GameObject root, Level level, Vector3 center, VersusLoader versus )
	{
		using var source = versus is null ? Host.Open() : null;
		var models = versus?.Assets.Models ?? Host.Catalog.Models;
		var instances = new Dictionary<(string, bool), Model>();
		var panels = new List<(PassageDoor Door, Vector3 Center)>();
		var untextured = Material.Create( $"{Host.Ident}_{name}_plain", "shaders/standard.shader" );
		untextured.Set( "g_tNormal", Host.FlatNormal );
		untextured.Set( "g_tAmbientOcclusion", Texture.White );
		untextured.Set( "g_tColor", Texture.White );
		untextured.Set( "g_vColorTint", new Vector3( 0.45f ) );
		GameObject sky = null;
		float radius = 0;

		foreach ( var item in level.Placements )
		{
			if ( !item.Visible && !item.Solid ) continue;
			var mesh = models[item.Model];
			var scale = item.Scale;
			// Perfectly flat source sheets still need an invertible transform.
			static float Axis( float x ) => MathF.Abs( x ) < 0.001f ? x < 0 ? -0.001f : 0.001f : x;
			scale = new Vector3( Axis( scale.x ), Axis( scale.y ), Axis( scale.z ) );
			bool mirrored = scale.x * scale.y * scale.z < 0;
			if ( !instances.TryGetValue( (item.Model, mirrored), out var model ) )
			{
				using var library = versus?.Assets.OpenModel( item.Model );
				model = ModelLoader.Build( Host, library ?? source, mesh, $"{Host.Ident}_{name}_{instances.Count}", mirrored, untextured, versus );
				instances.Add( (item.Model, mirrored), model );
				geometry.Add( model );
			}

			var rotation = item.Pose.Rotation;
			var origin = center;
			bool background = level.SkyOrigin.HasValue && (item.Model.Contains( "/skybox/" ) || item.Model.Contains( "_sky_" )) &&
				(item.Pose.Position - level.SkyOrigin.Value).Length < 900 && mesh.Sections.All( s => s.Surface is not null );
			if ( background )
			{
				sky ??= new GameObject( root, true, "Sky zone" );
				origin = level.SkyOrigin.Value;
			}
			var position = Convert( item.Pose.Position - origin ) - rotation * (Convert( item.Pivot ) * scale);
			var go = new GameObject( background ? sky : root, true, item.Model );
			go.LocalPosition = position;
			go.LocalRotation = rotation;
			go.LocalScale = scale;

			if ( item.Visible )
			{
				var renderer = go.AddComponent<ModelRenderer>();
				renderer.Model = model;
				if ( background ) renderer.RenderType = ModelRenderer.ShadowRenderType.Off;
			}
			if ( background )
			{
				foreach ( var corner in model.Bounds.Corners ) radius = MathF.Max( radius, (position + rotation * (corner * scale)).Length );
			}
			else if ( item.Solid && !mesh.Sections.All( s => s.Surface?.Contains( "lightbeam" ) == true ) )
			{
				go.AddComponent<ModelCollider>().Model = model;
				if ( item.Visible && item.Door is { } motion )
				{
					var slide = Convert( motion.Slide );
					if ( versus is null ) slide = rotation * slide;
					else if ( !SlidingPanel( model.Bounds, rotation, scale, slide ) ) continue;

					var door = go.AddComponent<PassageDoor>();
					door.Slide = slide;
					door.FrontYaw = motion.FrontYaw;
					door.BackYaw = motion.BackYaw;
					if ( !motion.Hatch && slide.Length > 1 )
						panels.Add( (door, position + rotation * (model.Bounds.Center * scale)) );
				}
			}
		}

		LinkPanels( panels );

		if ( sky is not null && radius > 0 )
		{
			sky.LocalScale = Vector3.One * (54000 / radius);
			sky.AddComponent<SkyZone>();
		}
	}

	// A door may have a separate pane of glass, a second face, or two
	// leaves that move apart. One press should move all of its pieces.
	static void LinkPanels( List<(PassageDoor Door, Vector3 Center)> panels )
	{
		static bool Together( PassageDoor a, PassageDoor b, Vector3 gap )
		{
			// The inner and outer skins of a slider can be on different
			// tracks. Telescoping leaves share an axis but travel different
			// distances. Never link a perpendicular slider around a corner.
			var alignment = Vector3.Dot( a.Slide.Normal, b.Slide.Normal );
			if ( gap.Length < 22 && MathF.Abs( alignment ) > 0.99f ) return true;
			float opposite = (a.Slide + b.Slide).Length;
			if ( opposite > 2 ) return false;
			float span = Vector3.Dot( gap, a.Slide.Normal );
			return span >= a.Slide.Length * 0.65f && span <= a.Slide.Length * 1.45f &&
				(gap - a.Slide.Normal * span).Length < 6;
		}

		while ( panels.Count > 0 )
		{
			var group = new List<(PassageDoor Door, Vector3 Center)> { panels[^1] };
			panels.RemoveAt( panels.Count - 1 );
			for ( int i = 0; i < group.Count; ++i )
			{
				var (door, at) = group[i];
				for ( int j = panels.Count - 1; j >= 0; --j )
				{
					var (other, point) = panels[j];
					if ( !Together( door, other, at - point ) ) continue;
					group.Add( panels[j] );
					panels.RemoveAt( j );
				}
			}

			if ( group.Count < 2 ) continue;
			foreach ( var (door, _) in group )
				door.Linked = group.Select( p => p.Door ).Where( d => d != door ).ToArray();
		}
	}

	// Versus uses the mover class for props and scenery too. Only
	// upright panels sliding along their width or height qualify.
	static bool SlidingPanel( BBox bounds, Rotation rotation, Vector3 scale, Vector3 slide )
	{
		var size = bounds.Size * scale;
		float x = MathF.Abs( size.x ), y = MathF.Abs( size.y ), width = MathF.Max( x, y );
		float height = MathF.Abs( size.z );
		if ( height < 54 || width < 22 || MathF.Min( x, y ) > width * 0.4f || MathF.Abs( rotation.Up.z ) < 0.95f ) return false;

		if ( MathF.Abs( slide.Normal.z ) > 0.99f )
			return slide.Length > height * 0.52f && slide.Length < height * 1.45f;

		var axis = x > y ? rotation.Forward : rotation.Left;
		return MathF.Abs( Vector3.Dot( axis, slide.Normal ) ) > 0.92f &&
			slide.Length > width * 0.55f && slide.Length < width * 1.6f;
	}

	void PlaceLights( GameObject root, Level level, Vector3 center )
	{
		var light = new GameObject( root, true, "Daylight" );
		light.WorldRotation = Rotation.From( 50, 30, 0 );
		var sun = light.AddComponent<DirectionalLight>();
		sun.LightColor = new Color( 0.31f, 0.33f, 0.4f );
		sun.SkyColor = new Color( 0.06f, 0.075f, 0.09f );
		sun.Shadows = true;
		light.AddComponent<AmbientLight>().Color = new Color( 0.15f, 0.17f, 0.19f );

		// Versus point and spot lights overlap without the original baked
		// shadows. Editor levels include additional fill lights. Reduce
		// their combined intensity to keep detail on bright indoor walls.
		float strength = name.StartsWith( "vs_ed_" ) ? 0.23f : IsVersus ? 0.45f : 1;

		foreach ( var item in level.Lights )
		{
			var go = new GameObject( root, true, "Fixture" );
			go.WorldPosition = Convert( item.Pose.Position - center );
			go.WorldRotation = item.Pose.Rotation;
			float radius = Math.Clamp( item.Radius * Unit, 16, 1600 );
			Sandbox.Light lamp;
			if ( item.Cone > 0 )
			{
				var spot = go.AddComponent<SpotLight>();
				spot.Radius = radius;
				spot.ConeInner = 1;
				spot.ConeOuter = item.Cone;
				spot.ConeInner = item.Cone * 0.6f;
				lamp = spot;
			}
			else
			{
				var point = go.AddComponent<PointLight>();
				point.Radius = radius;
				lamp = point;
			}
			lamp.Shadows = false;
			var color = new ColorHsv( item.Hue * 360f / 256, 1 - item.Saturation / 255f, 1 );
			lamp.LightColor = color.ToColor() * (item.Brightness / 128f * (item.Cone > 0 ? 2.5f : 0.85f) * strength);
		}
	}
}

// Wait until the mounted scene has enabled its static colliders.
public sealed class SpawnClearance : Component, Component.ExecuteInEditor
{
	// The editor copies the scene camera when it creates the viewport,
	// before OnStart runs. Seed it from the same landing as the first spawn.
	protected override void OnEnabled()
	{
		if ( !Scene.IsEditor ) return;
		var camera = GetComponentInChildren<CameraComponent>();
		if ( !camera.IsValid() ) return;
		camera.WorldPosition = FindLanding( Scene, WorldPosition, [] ) + Vector3.Up * 58;
	}

	protected override void OnStart()
	{
		var used = new List<Vector3>();
		foreach ( var spawn in GetComponentsInChildren<SpawnPoint>() )
		{
			spawn.WorldPosition = FindLanding( Scene, spawn.WorldPosition, used );
			used.Add( spawn.WorldPosition );
		}
	}

	// Some starts sit in vents or high above a drop. Keep a standing
	// player clear of the scenery and of other starts on the same floor.
	static Vector3 FindLanding( Scene scene, Vector3 start, List<Vector3> used )
	{
		var hull = new BBox( new Vector3( -16, -16, 3 ), new Vector3( 16, 16, 74 ) );
		bool HasExit( Vector3 ground )
		{
			for ( int i = 0; i < 8; ++i )
			{
				var dir = Rotation.FromYaw( 45 * i ).Forward;
				var end = ground + dir * 36;
				var step = scene.Trace.Ray( end + Vector3.Up * 14, end - Vector3.Up * 18 ).IgnoreDynamic().Run();
				if ( !step.Hit || step.Normal.z < 0.6f ) continue;
				var path = scene.Trace.Box( hull, ground, step.EndPosition ).IgnoreDynamic().Run();
				if ( !path.Hit && !path.StartedSolid ) return true;
			}

			return false;
		}

		for ( int radius = 0; radius <= 64; radius += 8 )
		{
			for ( int i = 0; i < (radius == 0 ? 1 : 16); ++i )
			{
				var point = start + Rotation.FromYaw( i * 22.5f ).Forward * radius;
				// A raised walkway can sit immediately beside a low crawlspace.
				var from = point + Vector3.Up * (radius < 32 ? 6 : 36);
				var floor = scene.Trace.Ray( from, point - Vector3.Up * 160 ).IgnoreDynamic().Run();
				if ( !floor.Hit || floor.Normal.z < 0.6f ) continue;
				var p = floor.EndPosition;
				if ( used.Any( other => MathF.Abs( other.z - p.z ) < 74 && (other - p).WithZ( 0 ).Length < 33 ) ) continue;
				var room = scene.Trace.Box( hull, p, p + Vector3.Up ).IgnoreDynamic().Run();
				if ( room.Hit || room.StartedSolid ) continue;
				if ( HasExit( p ) ) return p + Vector3.Up * 2;
			}
		}

		return start;
	}
}

// Sky meshes are authored around a miniature, separate origin in the map.
public sealed class SkyZone : Component, Component.ExecuteInEditor
{
	protected override void OnUpdate()
	{
		var camera = MapLoader.View( Scene );
		if ( !camera.IsValid() ) return;
		WorldPosition = camera.WorldPosition;
		if ( camera.ZFar < 62000 ) camera.ZFar = 62000;
	}
}
