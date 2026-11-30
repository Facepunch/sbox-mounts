using CreationEngine.Formats;
using Sandbox.Rendering;
using Sandbox.Volumes;

namespace CreationEngine;

/// <summary>
/// The light, fog and sky of one of Skyrim's worldspaces, going by its weather and the time of day.
/// </summary>
[Title( "Skyrim Sky" )]
[Category( "Creation Engine" )]
[Icon( "wb_twilight" )]
public sealed class SkyrimSky : Component, Component.ExecuteInEditor
{
	/// <summary>What the game has for where there's no climate.</summary>
	const uint DefaultClimate = 0x15F, DefaultWeather = 0x15E;

	const int SkySize = 128;

	/// <summary>How far up the sky's lower and upper colors are, as the sine of the angle.</summary>
	const float LowerHeight = 0.12f, UpperHeight = 0.6f;

	/// <summary>How sharp the sun and the glow around it are.</summary>
	const float SunPower = 1500, GlowPower = 24, GlowStrength = 0.15f;

	/// <summary>How far exposure can darken what's in the sun.</summary>
	const float MinExposure = 0.5f;

	/// <summary>How far the ambient light reaches, which is past any worldspace.</summary>
	const float AmbientReach = 1000000;

	/// <summary>The game that has the worldspace.</summary>
	[Property] public string Mount { get; set; }

	/// <summary>The editor ID of the worldspace.</summary>
	[Property] public string World { get; set; }

	/// <summary>In hours.</summary>
	[Property, Sync( SyncFlags.FromHost ), Range( 0, 24 )] public float TimeOfDay { get; set; } = 13;

	/// <summary>The editor ID of the weather. The worldspace's most likely weather is used if it's left out.</summary>
	[Property, Sync( SyncFlags.FromHost )] public string Weather { get; set; }

	(float Time, string Weather)? shown;
	GameObject root;
	DirectionalLight sun;
	LightProbeVolume ambient;
	Fog fog;
	SkyBox2D sky;
	Tonemapping tonemapping;
	ColorAdjustments adjustments;
	Texture skyTexture;
	Color32 water = Color32.White;
	Color32 effects = Color32.White;

	protected override void OnEnabled() => shown = null;

	protected override void OnUpdate()
	{
		if ( shown == (TimeOfDay, Weather) || Sandbox.Mounting.Directory.Get( Mount ) is not SkyrimMount { IsMounted: true, GamePlugins: { } plugins } mount || mount.FindWorld( World ) is not { } world )
			return;

		shown = (TimeOfDay, Weather);
		var climate = plugins.FindClimate( world ) ?? plugins.Climates.GetValueOrDefault( DefaultClimate );
		var weather = plugins.Weathers.Values.FirstOrDefault( x => x.EditorId == Weather )
			?? plugins.Weathers.GetValueOrDefault( climate?.MostLikely ?? 0 ) ?? plugins.Weathers.GetValueOrDefault( DefaultWeather );
		if ( climate is not null && weather is not null && !Application.IsDedicatedServer )
			Show( mount, plugins, climate, weather );
	}

	/// <summary>Water and effects go by these.</summary>
	protected override void OnPreRender()
	{
		Scene.RenderAttributes.Set( "HasCreationSky", skyTexture.IsValid() );
		Scene.RenderAttributes.Set( "HasCreationEffectLight", skyTexture.IsValid() );
		if ( !skyTexture.IsValid() )
			return;
		Scene.RenderAttributes.Set( "CreationEffectLight", new Vector3( effects.r, effects.g, effects.b ) / 255 );
		skyTexture.MarkUsed( ushort.MaxValue );
		Scene.RenderAttributes.Set( "CreationSkyIndex", skyTexture.Index );
		// Below the surface, there's another fog.
		Scene.RenderAttributes.Set( "CreationSkyFog", fog is { Active: true } ? new Vector4( fog.Color.r, fog.Color.g, fog.Color.b, fog.MaximumOpacity ) : Vector4.Zero );
		Scene.RenderAttributes.Set( "WaterMultiplier", new Vector3( water.r, water.g, water.b ) / 255 );
	}

	protected override void OnDisabled()
	{
		root?.Destroy();
		root = null;
		skyTexture = null;
		Scene?.RenderAttributes.Set( "HasCreationSky", false );
		Scene?.RenderAttributes.Set( "HasCreationEffectLight", false );
		Scene?.RenderAttributes.Set( "WaterMultiplier", Vector3.One );
	}

	T AddPart<T>( string name ) where T : Component, new()
	{
		var part = new GameObject( root, true, name ) { Flags = root.Flags };
		return part.AddComponent<T>( false );
	}

	void Show( SkyrimMount mount, SkyrimPlugins plugins, SkyrimClimate climate, SkyrimWeather weather )
	{
		using var scope = Scene.Push();
		if ( !root.IsValid() )
		{
			root = new GameObject( GameObject, true, "Weather" ) { Flags = GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked };
			sun = AddPart<DirectionalLight>( "Sun" );
			ambient = AddPart<LightProbeVolume>( "Ambient" );
			ambient.AddComponent<CreationAmbient>();
			fog = AddPart<Fog>( "Fog" );
			sky = AddPart<SkyBox2D>( "Sky" );
			var volume = AddPart<PostProcessVolume>( "Image Space" );
			volume.SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };
			tonemapping = volume.AddComponent<Tonemapping>();
			adjustments = volume.AddComponent<ColorAdjustments>();
			volume.Enabled = true;
		}

		var mix = climate.Mix( TimeOfDay );
		int main = Enumerable.Range( 0, SkyrimWeather.Times ).MaxBy( x => mix[x] );
		var imageSpace = main < weather.ImageSpaces.Count ? plugins.ImageSpaces.GetValueOrDefault( weather.ImageSpaces[main] ) : null;
		if ( imageSpace is not null )
			SkyrimLight.SetImageSpace( tonemapping, adjustments, imageSpace );
		// Weathers have much more saturation than cells do, to make up for how the game's tonemapping washes out sunlight.
		// The engine's doesn't, which leaves nothing to make up for.
		adjustments.Saturation = 1;
		tonemapping.MinimumExposure = MinExposure;

		var lighting = weather.LightingAt( mix );
		var toSun = Units.ToDirection( climate.DirectionToSun( TimeOfDay ) );
		sun.WorldRotation = Rotation.LookAt( -toSun );
		sun.LightColor = SkyrimLight.ToLinear( lighting.DirectionalColor, 1 ) * (imageSpace?.SunlightScale ?? 1);
		sun.Shadows = true;
		sun.BakeLightIndex = SkyrimLight.DirectionalIndex;
		sun.Enabled = true;

		fog.Enabled = lighting.FogFar > lighting.FogNear && lighting.FogMax > 0;
		if ( fog.Enabled )
			SkyrimLight.SetFog( fog, lighting, mount.Units );

		if ( !Graphics.IsAvailable )
			return;

		ambient.Enabled = false;
		ambient.Bounds = new BBox( new Vector3( -AmbientReach ), new Vector3( AmbientReach ) );
		(ambient.Texture, ambient.IndicesTexture, ambient.ScalarsTexture) = SkyrimLight.CreateProbe( lighting, true,
			( name, depth, format, data ) => Texture.CreateVolume( 1, 1, depth, format ).WithName( $"{Mount}/{World}/{name}" ).WithStaticUsage().WithData( data ).Finish() );
		ambient.Enabled = true;

		var material = Material.Load( "materials/skybox/skybox_day_01.vmat" ).CreateCopy();
		material.SetFeature( "F_TEXTURE_FORMAT2", 1 );
		skyTexture = CreateSky( weather, mix, toSun, imageSpace?.SkyScale ?? 1 );
		water = weather.WaterAt( mix );
		effects = weather.ColorAt( SkyrimSkyColor.Effects, mix );
		material.Set( "g_tSkyTexture", skyTexture );
		material.Set( "g_flBrightnessExposureBias", 0f );
		material.Set( "g_flRenderOnlyExposureBias", 0f );
		sky.Enabled = false;
		sky.SkyMaterial = material;
		// The ambient light is already what comes from the sky.
		sky.SkyIndirectLighting = false;
		sky.Enabled = true;
	}

	/// <summary>
	/// The sky as a cubemap, which everything else that shows it can make use of.
	/// </summary>
	static Texture CreateSky( SkyrimWeather weather, Vector4 mix, Vector3 toSun, float brightness )
	{
		const int faces = 6, channels = 4;
		Color At( SkyrimSkyColor kind ) => SkyrimLight.ToLinear( weather.ColorAt( kind, mix ), brightness );
		Color horizon = At( SkyrimSkyColor.Horizon ), lower = At( SkyrimSkyColor.Lower ), upper = At( SkyrimSkyColor.Upper ), sun = At( SkyrimSkyColor.Sun );

		var data = new byte[SkySize * SkySize * faces * channels * sizeof( ushort )];
		for ( int face = 0; face < faces; face++ )
		{
			for ( int y = 0; y < SkySize; y++ )
			{
				for ( int x = 0; x < SkySize; x++ )
				{
					float u = (x + 0.5f) / SkySize * 2 - 1, v = (y + 0.5f) / SkySize * 2 - 1;
					var direction = (face switch
					{
						0 => new Vector3( 1, -v, -u ),
						1 => new Vector3( -1, -v, u ),
						2 => new Vector3( u, 1, v ),
						3 => new Vector3( u, -1, -v ),
						4 => new Vector3( u, -v, 1 ),
						_ => new Vector3( -u, -v, -1 )
					}).Normal;

					float height = Math.Max( direction.z, 0 );
					var color = height < LowerHeight
						? Color.Lerp( horizon, lower, height / LowerHeight )
						: Color.Lerp( lower, upper, Math.Min( (height - LowerHeight) / (UpperHeight - LowerHeight), 1 ) );
					float toward = Math.Max( Vector3.Dot( direction, toSun ), 0 );
					if ( direction.z > 0 )
						color += sun * (MathF.Pow( toward, SunPower ) + MathF.Pow( toward, GlowPower ) * GlowStrength);

					int offset = ((face * SkySize + y) * SkySize + x) * channels;
					Write( offset, color.r );
					Write( offset + 1, color.g );
					Write( offset + 2, color.b );
					Write( offset + 3, 1 );
				}
			}
		}
		return Texture.CreateCube( SkySize, SkySize, ImageFormat.RGBA16161616F ).WithStaticUsage().WithData( data ).Finish();

		void Write( int index, float value ) => BitConverter.TryWriteBytes( data.AsSpan( index * sizeof( ushort ) ), (Half)value );
	}
}
