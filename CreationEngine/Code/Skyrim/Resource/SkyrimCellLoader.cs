using CreationEngine.Formats;
using Sandbox.Volumes;

namespace CreationEngine;

/// <summary>
/// Adds the ambient light and fog of an interior cell.
/// </summary>
public sealed class SkyrimCellLoader( SkyrimPlugins plugins, InteriorCell cell ) : CellLoader( plugins, cell )
{
	/// <summary>How far the ambient light reaches past everything in the cell.</summary>
	const float AmbientMargin = 4096;

	protected override void AddSurroundings( IReadOnlyList<BBox> contents )
	{
		var look = SkyrimPlugins.ReadLook( Cell );
		if ( plugins.ResolveLighting( look ) is { } lighting )
		{
			AddAmbient( lighting, AddDirectional( lighting ), contents );
			if ( lighting.FogFar > lighting.FogNear && lighting.FogMax > 0 )
				SkyrimLight.SetFog( new GameObject( true, "Fog" ).AddComponent<Fog>(), lighting, Host.Units );
		}
		if ( plugins.ImageSpaces.TryGetValue( look.ImageSpace, out var imageSpace ) )
			AddImageSpace( imageSpace );
	}

	// The scene only refers to these by name, so they have to be kept for as long as it's loaded.
	readonly List<Texture> textures = [];

	protected override void OnSceneUnloaded() => textures.Clear();

	Texture CreateProbeTexture( string name, int depth, ImageFormat format, byte[] data )
	{
		var texture = Texture.CreateVolume( 1, 1, depth, format ).WithName( $"{Host.Ident}/{Path}/{name}" ).WithStaticUsage().WithData( data ).Finish();
		textures.Add( texture );
		return texture;
	}

	static void AddImageSpace( ImageSpace imageSpace )
	{
		var volume = new GameObject( true, "Image Space" ).AddComponent<PostProcessVolume>();
		volume.SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };
		SkyrimLight.SetImageSpace( volume.AddComponent<Tonemapping>(), volume.AddComponent<ColorAdjustments>(), imageSpace );
	}

	/// <summary>
	/// Adds a single light probe, since the ambient light is the same throughout the cell.
	/// </summary>
	void AddAmbient( CellLighting lighting, bool hasDirectional, IReadOnlyList<BBox> contents )
	{
		if ( contents.Count == 0 || !Graphics.IsAvailable )
			return;

		var volume = new GameObject( true, "Ambient" ).AddComponent<LightProbeVolume>( false );
		volume.Bounds = BBox.FromBoxes( contents ).Grow( AmbientMargin );
		(volume.Texture, volume.IndicesTexture, volume.ScalarsTexture) = SkyrimLight.CreateProbe( lighting, hasDirectional, CreateProbeTexture );
		volume.Enabled = true;
		volume.AddComponent<CreationAmbient>();
	}

	static bool AddDirectional( CellLighting lighting )
	{
		var color = SkyrimLight.ToLinear( lighting.DirectionalColor, Math.Max( lighting.DirectionalFade, 0 ) );
		if ( color is { r: 0, g: 0, b: 0 } )
			return false;

		// Like spot lights, it shines along the game's +X to begin with.
		float turn = -((float)lighting.DirectionalRotation.Turn).DegreeToRadian();
		float tilt = ((float)lighting.DirectionalRotation.Tilt).DegreeToRadian();
		var direction = new Vector3( MathF.Cos( tilt ) * MathF.Cos( turn ), MathF.Cos( tilt ) * MathF.Sin( turn ), -MathF.Sin( tilt ) );

		var go = new GameObject( true, "Directional" ) { WorldRotation = Rotation.LookAt( Units.ToDirection( direction ) ) };
		var light = go.AddComponent<DirectionalLight>();
		light.LightColor = color;
		// It stands in for bounced light, which has to get past the walls.
		light.Shadows = false;
		light.BakeLightIndex = SkyrimLight.DirectionalIndex;
		return true;
	}
}
