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

	public override string Title => System.IO.Path.GetFileNameWithoutExtension( file ).Replace( '_', ' ' );

	protected override void BuildScene()
	{
		using var data = Host.Files.OpenRead( $"Data/Maps/{file}" );
		if ( data.Length is < 40 or > 64 * 1024 * 1024 ) throw new InvalidDataException( "Invalid level size." );
		var bytes = new byte[(int)data.Length];
		data.ReadExactly( bytes );
		using var stream = new MemoryStream( bytes, writable: false );
		var level = new Level( stream, name );
		var center = level.Starts[0].Position;
		var root = new GameObject( true, Title );
		var shell = WorldLoader.Build( Host, level.World, center, $"{Host.Ident}_{name}_bsp" );
		root.AddComponent<ModelRenderer>().Model = shell;
		root.AddComponent<ModelCollider>().Model = shell;

		foreach ( var start in level.Starts )
		{
			var spawn = new GameObject( root, true, "Player start" );
			spawn.WorldPosition = Convert( start.Position - center );
			spawn.WorldRotation = start.Rotation;
			spawn.AddComponent<SpawnPoint>();
		}

		PlaceMeshes( root, level, center );
		PlaceLights( root, level, center );
	}

	void PlaceMeshes( GameObject root, Level level, Vector3 center )
	{
		using var source = Host.Open();
		var instances = new Dictionary<(string, bool), Model>();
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
			var mesh = Host.Catalog.Models[item.Model];
			var scale = item.Scale;
			// Perfectly flat source sheets still need an invertible transform.
			static float Axis( float x ) => MathF.Abs( x ) < 0.001f ? x < 0 ? -0.001f : 0.001f : x;
			scale = new Vector3( Axis( scale.x ), Axis( scale.y ), Axis( scale.z ) );
			bool mirrored = scale.x * scale.y * scale.z < 0;
			if ( !instances.TryGetValue( (item.Model, mirrored), out var model ) )
			{
				model = ModelLoader.Build( Host, source, mesh, $"{Host.Ident}_{name}_{instances.Count}", mirrored, untextured );
				instances.Add( (item.Model, mirrored), model );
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
			}
		}

		if ( sky is not null && radius > 0 )
		{
			sky.LocalScale = Vector3.One * (54000 / radius);
			sky.AddComponent<SkyZone>();
		}
	}

	static void PlaceLights( GameObject root, Level level, Vector3 center )
	{
		var light = new GameObject( root, true, "Daylight" );
		light.WorldRotation = Rotation.From( 50, 30, 0 );
		var sun = light.AddComponent<DirectionalLight>();
		sun.LightColor = new Color( 0.31f, 0.33f, 0.4f );
		sun.SkyColor = new Color( 0.06f, 0.075f, 0.09f );
		sun.Shadows = true;
		light.AddComponent<AmbientLight>().Color = new Color( 0.15f, 0.17f, 0.19f );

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
			lamp.LightColor = color.ToColor() * (item.Brightness / 128f * (item.Cone > 0 ? 2.5f : 0.85f));
		}
	}
}

// Sky meshes are authored around a miniature, separate origin in the map.
public sealed class SkyZone : Component, Component.ExecuteInEditor
{
	protected override void OnUpdate()
	{
		if ( !Scene.Camera.IsValid() ) return;
		WorldPosition = Scene.Camera.WorldPosition;
		if ( Scene.Camera.ZFar < 62000 ) Scene.Camera.ZFar = 62000;
	}
}
