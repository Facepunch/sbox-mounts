using System.Collections.Generic;
using Sandbox.Rendering;

namespace UnrealEngine4;

/// <summary>
/// Underwater screen effect: distortion, tint and vignette while the camera is below a water surface inside one
/// of the ocean or pool volumes. Draws nothing when the camera is above water, so it costs nothing out of the water.
/// </summary>
public sealed class TowerUniteUnderwater : BasePostProcess<TowerUniteUnderwater>
{
	/// <summary>Water volumes in world space (ocean tiles and pools); the camera is underwater when inside one below its surface.</summary>
	[Property] public List<BBox> Tiles { get; set; } = [];

	static readonly List<TowerUniteOceanEffect> Sources = [];
	static Material? _material;

	internal static void Register( TowerUniteOceanEffect source )
	{
		if ( !Sources.Contains( source ) ) Sources.Add( source );
	}

	internal static void Unregister( TowerUniteOceanEffect source ) => Sources.Remove( source );

	public override void Render()
	{
		if ( Camera is not { IsValid: true } camera ) return;
		if ( !IsUnderwater( camera.WorldPosition ) ) return;
		_material ??= Material.FromShader( "shaders/towerunite/underwater.shader" );
		if ( _material is not { IsError: false } ) return;
		Attributes.Set( "Strength", 1f );
		Attributes.Set( "EffectTime", Time.Now );
		Attributes.Set( "FogAmount", 0.82f );
		Attributes.Set( "FogColor", new Vector3( 0.01f, 0.07f, 0.14f ) );
		Attributes.Set( "Tint", new Vector3( 0.5f, 0.82f, 1.0f ) );
		Attributes.Set( "Vignette", 0.35f );
		var blit = BlitMode.WithBackbuffer( _material, Stage.AfterPostProcess, 200, false );
		blit.Attributes = Attributes;
		Blit( blit, "TowerUniteUnderwater" );
	}

	bool IsUnderwater( Vector3 position )
	{
		for ( var i = Sources.Count - 1; i >= 0; i-- )
		{
			var source = Sources[i];
			if ( !source.IsValid() || !source.GameObject.IsValid() )
			{
				Sources.RemoveAt( i );
				continue;
			}
			if ( Inside( source.Tiles, position ) ) return true;
		}
		return Inside( Tiles, position );
	}

	static bool Inside( List<BBox> tiles, Vector3 position )
	{
		foreach ( var tile in tiles )
			if ( position.x >= tile.Mins.x && position.x <= tile.Maxs.x && position.y >= tile.Mins.y && position.y <= tile.Maxs.y
				&& position.z < tile.Maxs.z && position.z >= tile.Mins.z )
				return true;
		return false;
	}
}

/// <summary>Puts the underwater effect on the scene camera once it exists.</summary>
public sealed class TowerUniteOceanEffect : Component
{
	[Property] public List<BBox> Tiles { get; set; } = [];

	protected override void OnUpdate()
	{
		TowerUniteUnderwater.Register( this );
		if ( Scene.Camera is not { } camera || !camera.IsValid() ) return;
		var effect = camera.Components.GetOrCreate<TowerUniteUnderwater>();
		if ( !ReferenceEquals( effect.Tiles, Tiles ) ) effect.Tiles = Tiles;
	}

	protected override void OnDestroy() => TowerUniteUnderwater.Unregister( this );
}
