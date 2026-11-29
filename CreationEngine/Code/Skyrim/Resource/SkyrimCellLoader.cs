using CreationEngine.Formats;
using Sandbox.Rendering;
using Sandbox.Volumes;

namespace CreationEngine;

/// <summary>
/// Adds the lights, fog and weapons of an interior cell.
/// </summary>
public sealed class SkyrimCellLoader( SkyrimPlugins plugins, InteriorCell cell ) : CellLoader( plugins, cell )
{
	/// <summary>
	/// Skyrim's lights fade out with 1 - (distance / radius)², in gamma space. These scale the engine's inverse and
	/// inverse square falloffs for the closest fit to that in linear space.
	/// </summary>
	const float InverseFit = 0.474f, InverseSquareFit = 0.16f;

	/// <summary>The engine's quadratic attenuation is for this distance, squared.</summary>
	const float QuadraticScale = 100 * 100;

	const float Gamma = 2.2f;

	/// <summary>How far the ambient light reaches past everything in the cell.</summary>
	const float AmbientMargin = 4096;

	const byte DirectionalIndex = 0;

	const float MaxSpotAngle = 85;

	/// <summary>Keys in one loop of flickering, and how many of those there are to each of the light's cycles.</summary>
	const int FlickerKeys = 32, FlickerKeysPerCycle = 4;

	const int PulseKeys = 16;

	/// <summary>
	/// The fog's color goes from near to far as it gets thicker, but the engine's only has one. This is where in between
	/// is closest, since thicker fog matters more.
	/// </summary>
	const float FogColorFraction = 0.75f;

	/// <summary>The range of the most that exposure can brighten a view, from the engine's default up.</summary>
	const float MinMaxExposure = 3, MaxMaxExposure = 8;

	protected override Reference Resolve( Reference reference ) => reference with { Base = plugins.ResolveItem( reference ) };

	protected override bool AddReference( Reference reference )
	{
		if ( plugins.Lights.TryGetValue( reference.Base, out var light ) )
		{
			AddLight( reference, light );
			return true;
		}
		return plugins.Weapons.TryGetValue( reference.Base, out var weapon ) && AddWeapon( reference, weapon );
	}

	/// <summary>
	/// Add a weapon that can be picked up. Those that aren't mounted, such as ranged ones for now, are like any other item.
	/// </summary>
	bool AddWeapon( Reference reference, WeaponForm form )
	{
		if ( ((SkyrimMount)Host).FindWeapon( form ) is not { } path || GameObject.GetPrefab( $"mount://{Host.Ident}/{path}" ) is not { } prefab || !prefab.IsValid() )
			return false;

		var go = prefab.Clone( new CloneConfig { Transform = Transform.Zero.WithScale( reference.Scale ), StartEnabled = true, Name = form.EditorId } );
		Place( go, reference.Placement );
		// Many hang on walls, or lean against something.
		if ( go.GetComponent<Rigidbody>() is { } body )
			body.StartAsleep = true;
		return true;
	}

	protected override (SoundEvent Open, SoundEvent Close) FindSounds( Reference reference, NifDoor door )
	{
		var (open, close) = plugins.FindSounds( reference.Base, door );
		return (LoadSound( open ), LoadSound( close ));

		SoundEvent LoadSound( SoundForm sound ) =>
			sound?.Files.Any( Host.HasFile ) == true ? GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{SkyrimWeapons.SoundPath( sound )}" ) : null;
	}

	protected override void AddSurroundings( IReadOnlyList<BBox> contents )
	{
		var look = SkyrimPlugins.ReadLook( Cell );
		if ( plugins.ResolveLighting( look ) is { } lighting )
		{
			AddAmbient( lighting, AddDirectional( lighting ), contents );
			AddFog( lighting );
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

	/// <summary>A gamma space color, scaled by a fade, in linear space.</summary>
	static Color ToLinear( Color32 color, float fade )
	{
		return new Color( Channel( color.r ), Channel( color.g ), Channel( color.b ) );

		float Channel( byte value ) => MathF.Pow( value / 255f * fade, Gamma );
	}

	void AddLight( Reference reference, LightForm form )
	{
		var adjustment = SkyrimPlugins.ReadLightAdjustment( reference );
		float fade = form.Fade + adjustment.Fade;
		float radius = (form.Radius + adjustment.Radius) * Host.Units.Scale;
		if ( fade <= 0 || radius <= 0 )
			return;

		var go = new GameObject( true, form.EditorId );
		Place( go, reference.Placement );

		Light light;
		if ( form.IsSpot )
		{
			// They shine along the game's +X.
			go.WorldRotation *= Rotation.LookAt( Vector3.Right, Vector3.Up );
			var spot = go.AddComponent<SpotLight>();
			spot.Radius = radius;
			spot.Attenuation = QuadraticScale / (InverseSquareFit * radius * radius);
			spot.ConeInner = 0;
			spot.ConeOuter = Math.Clamp( (form.FieldOfView + adjustment.FieldOfView) / 2, 1, MaxSpotAngle );
			light = spot;
		}
		else
		{
			var point = go.AddComponent<PointLight>();
			point.Radius = radius;
			point.Attenuation = 0;
			point.LinearAttenuation = 1 / (InverseFit * radius);
			light = point;
		}

		light.LightColor = ToLinear( form.Color, fade );
		light.Shadows = form.HasShadows;
		Animate( light, form, fade, reference.FormId );
	}

	static void Animate( Light light, LightForm form, float fade, uint seed )
	{
		if ( !form.Flickers && !form.Pulses || form.Amplitude <= 0 || form.Frequency <= 0 )
			return;

		// Everyone should see a light do the same thing.
		var random = new Random( (int)seed );
		int count = form.Flickers ? FlickerKeys : PulseKeys;
		var keys = new Curve.Frame[count + 1];
		for ( int i = 0; i < count; i++ )
		{
			float time = (float)i / count;
			float drop = form.Flickers ? random.NextSingle() : (1 - MathF.Cos( time * MathF.Tau )) / 2;
			keys[i] = new Curve.Frame( time, MathF.Pow( Math.Max( 1 - drop * form.Amplitude / fade, 0 ), Gamma ) );
		}
		keys[count] = new Curve.Frame( 1, keys[0].Value );

		light.AnimationPattern = LightAnimationPattern.Custom;
		light.AnimationCurve = new Curve( keys );
		light.AnimationDuration = (form.Flickers ? (float)FlickerKeys / FlickerKeysPerCycle : 1) / form.Frequency;
		light.AnimationTimeOffset = random.NextSingle() * light.AnimationDuration;
		light.AnimationEnabled = true;
	}

	/// <summary>
	/// Adds a single light probe, since the ambient light is the same throughout the cell.
	/// </summary>
	void AddFog( CellLighting lighting )
	{
		if ( lighting.FogFar <= lighting.FogNear || lighting.FogMax <= 0 )
			return;

		// Blending in gamma space over something dark is the same as raising how much there is to the gamma.
		var fog = new GameObject( true, "Fog" ).AddComponent<Fog>();
		fog.Mode = FogMode.Distance;
		fog.DistanceRange = new Vector2( lighting.FogNear, lighting.FogFar ) * Host.Units.Scale;
		fog.FalloffExponent = lighting.FogPower * Gamma;
		fog.MaximumOpacity = MathF.Pow( Math.Min( lighting.FogMax, 1 ), Gamma );
		fog.ColorSource = FogColorSource.Constant;
		fog.Color = ToLinear( Color32.Lerp( lighting.FogNearColor, lighting.FogFarColor, FogColorFraction ), 1 );
		fog.SunLightingEnabled = false;
	}

	static void AddImageSpace( ImageSpace imageSpace )
	{
		var volume = new GameObject( true, "Image Space" ).AddComponent<PostProcessVolume>();
		volume.SceneVolume = new SceneVolume { Type = SceneVolume.VolumeTypes.Infinite };

		var tonemapping = volume.AddComponent<Tonemapping>();
		tonemapping.MinimumExposure = 1;
		tonemapping.MaximumExposure = Math.Clamp( imageSpace.EyeAdaptStrength, MinMaxExposure, MaxMaxExposure );

		// Contrast is left out, since the game's is around the average of what's seen and the engine's is around gray.
		var adjustments = volume.AddComponent<ColorAdjustments>();
		adjustments.Saturation = imageSpace.Saturation;
		adjustments.Brightness = imageSpace.Brightness;
	}

	void AddAmbient( CellLighting lighting, bool hasDirectional, IReadOnlyList<BBox> contents )
	{
		if ( contents.Count == 0 || !Graphics.IsAvailable )
			return;

		// A probe's sides are for what faces +X, +Y, +Z, -X, -Y and -Z, and are lit by what travels the other way.
		// For +X, that's what travels along -Y in the game's space.
		ReadOnlySpan<int> sides = [3, 0, 5, 2, 1, 4];
		var data = new byte[sides.Length * 4 * sizeof( ushort )];
		for ( int i = 0; i < sides.Length; i++ )
		{
			var color = ToLinear( lighting.Ambient[sides[i]], 1 );
			Write( data, i * 4, color.r );
			Write( data, i * 4 + 1, color.g );
			Write( data, i * 4 + 2, color.b );
			Write( data, i * 4 + 3, 1 );
		}

		// What's lit by a probe only gets directional light that the probe has the index and strength of.
		byte[] indices = [255, 255, 255, 255];
		var strengths = new byte[indices.Length * sizeof( ushort )];
		if ( hasDirectional )
		{
			indices[0] = DirectionalIndex;
			Write( strengths, 0, 1 );
		}

		var volume = new GameObject( true, "Ambient" ).AddComponent<LightProbeVolume>( false );
		volume.Bounds = BBox.FromBoxes( contents ).Grow( AmbientMargin );
		volume.Texture = CreateProbeTexture( "ambient", sides.Length, ImageFormat.RGBA16161616F, data );
		volume.IndicesTexture = CreateProbeTexture( "indices", 1, ImageFormat.RGBA8888, indices );
		volume.ScalarsTexture = CreateProbeTexture( "strengths", 1, ImageFormat.RGBA16161616F, strengths );
		volume.Enabled = true;

		static void Write( byte[] data, int index, float value ) => BitConverter.TryWriteBytes( data.AsSpan( index * sizeof( ushort ) ), (Half)value );
	}

	static bool AddDirectional( CellLighting lighting )
	{
		var color = ToLinear( lighting.DirectionalColor, Math.Max( lighting.DirectionalFade, 0 ) );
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
		light.BakeLightIndex = DirectionalIndex;
		return true;
	}
}
