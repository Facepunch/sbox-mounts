using System;
using System.Collections.Generic;
using System.Linq;
using UnrealEngine4.Formats;

namespace UnrealEngine4;

sealed class WorldLoader( string package ) : SceneLoader<TowerUniteMount>
{
	readonly string _package = package;
	readonly List<Model> _models = [];

	protected override void BuildScene()
	{
		var scene = Host.ReadWorld( _package );
		var root = new GameObject( true, Name ) { NetworkMode = NetworkMode.Never };
		var geometry = new GameObject( root, true, "World" ) { IsStatic = true };
		geometry.Tags.Add( "world" );

		foreach ( var mesh in scene.Meshes )
		{
			Model model;
			try
			{
				model = Host.GetOrBuildModel( mesh.MeshPackage, mesh.MaterialOverrides );
			}
			catch ( Exception )
			{
				continue;
			}
			if ( model is not { IsError: false } ) continue;
			var name = mesh.MeshPackage[( mesh.MeshPackage.LastIndexOf( '/' ) + 1 )..];
			var go = new GameObject( geometry, true, name )
			{
				IsStatic = true,
				LocalTransform = Ue4Convert.ToTransform( mesh.Transform )
			};
			go.AddComponent<ModelRenderer>().Model = model;
			if ( model.Physics is not null )
				go.AddComponent<ModelCollider>().Static = true;
			_models.Add( model );
		}

		var hasDirectional = false;
		var skyColors = new List<Color>();
		foreach ( var light in scene.Lights )
		{
			if ( light.Kind.Equals( "Sky", StringComparison.OrdinalIgnoreCase ) )
			{
				skyColors.Add( Ue4Convert.ToColor( light.Color ) );
				continue;
			}
			var go = new GameObject( root, true, $"{light.Kind}Light" ) { LocalTransform = Ue4Convert.ToTransform( light.Transform ) };
			var baseColor = Ue4Convert.ToColor( light.Color );
			if ( light.Kind.Equals( "Directional", StringComparison.OrdinalIgnoreCase ) )
			{
				var directional = go.AddComponent<DirectionalLight>();
				directional.LightColor = baseColor;
				directional.Intensity = light.Intensity / MathF.PI;
				directional.Shadows = light.CastShadows;
				hasDirectional = true;
			}
			else if ( light.Kind.Equals( "Spot", StringComparison.OrdinalIgnoreCase ) || light.Kind.Equals( "Rect", StringComparison.OrdinalIgnoreCase ) )
			{
				var spot = go.AddComponent<SpotLight>();
				spot.Radius = light.AttenuationRadius * Ue4Convert.InchesPerCentimeter;
				var mult = light.Intensity / 5000f;
				spot.LightColor = new Color( baseColor.r * mult, baseColor.g * mult, baseColor.b * mult, 1f );
				spot.ConeInner = light.Kind.Equals( "Rect", StringComparison.OrdinalIgnoreCase ) ? 80f : light.InnerConeAngle;
				spot.ConeOuter = light.Kind.Equals( "Rect", StringComparison.OrdinalIgnoreCase ) ? 89f : light.OuterConeAngle;
				spot.Shadows = light.CastShadows;
			}
			else
			{
				var point = go.AddComponent<PointLight>();
				point.Radius = light.AttenuationRadius * Ue4Convert.InchesPerCentimeter;
				var mult = light.Intensity / 5000f;
				point.LightColor = new Color( baseColor.r * mult, baseColor.g * mult, baseColor.b * mult, 1f );
				point.Shadows = light.CastShadows;
			}
		}

		if ( skyColors.Count > 0 )
		{
			var ambient = new Color(
				skyColors.Average( c => c.r ) * 0.3f,
				skyColors.Average( c => c.g ) * 0.3f,
				skyColors.Average( c => c.b ) * 0.3f,
				1f );
			root.AddComponent<AmbientLight>().Color = ambient;
		}
		else if ( !hasDirectional )
		{
			root.AddComponent<AmbientLight>().Color = new Color( 0.25f, 0.25f, 0.25f, 1f );
		}

		foreach ( var spawn in scene.Spawns )
		{
			var go = new GameObject( root, true, "PlayerStart" ) { LocalTransform = Ue4Convert.ToTransform( spawn.Transform ) };
			go.AddComponent<SpawnPoint>();
		}
	}

	protected override void OnSceneUnloaded()
	{
		_models.Clear();
		Host.ReleaseSceneModels();
	}
}
