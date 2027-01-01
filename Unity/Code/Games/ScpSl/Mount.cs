namespace Unity.ScpSl;

/// <summary>SCP: Secret Laboratory, a Unity 6 game in the high definition render pipeline.</summary>
public sealed class Mount : GameMount
{
	public override string Ident => "scpsl";
	public override string Title => "SCP: Secret Laboratory";
	public override long? SteamAppId => 700330;
	protected override string DataFolder => "SCPSL_Data";

	enum Layer
	{
		UI = 5,
		Player = 8,
		Viewmodel = 10,
		Hitbox = 13,
		InvisibleCollider = 16,
		Ragdoll = 17,
		VisionBlocker = 23
	}

	// The facility's zones are put together from room prefabs when a round starts. Only the scene they're placed in is a map.
	internal override bool IsMap( string scene ) => scene == "Facility";
	// The standard shader plus what the game's Shader Graphs do: painted layers, tints, snow, thinning frost, fog over pits.
	internal override string StandardShader => "shaders/unity/scpsl.shader";
	static readonly HashSet<string> ColorSlots = ["g_tSnowColor", "g_tLayer1Color", "g_tLayer2Color", "g_tLayer3Color", "g_tNoise", "g_tDistortion",
		"g_tParallaxMap", "g_tPocketTexture", "g_tPocketBlend", "g_tPocketWarp"];
	internal override bool IsColorSlot( string name ) => ColorSlots.Contains( name );

	// Characters' heads, and some whole bodies, are drawn on the hitbox layer, so it only keeps them out of the way.
	internal override bool IsHidden( int layer ) => (Layer)layer is Layer.UI or Layer.Viewmodel or Layer.InvisibleCollider
		or Layer.VisionBlocker;

	internal override bool IsPassable( SceneNode node ) => (Layer)node.Layer is Layer.Player or Layer.Viewmodel or Layer.Hitbox
		or Layer.Ragdoll or Layer.VisionBlocker;

	// Each zone's rooms are prefabs marked with the script the map generator places them by.
	internal override bool IsRoom( SceneNode root ) => root.Components.Any( c => c.Class == ClassId.MonoBehaviour
		&& ScriptData.Read( c ).Name is "RoomIdentifier" or "MultiLevelRoomIdentifier" );

	// Green glass boxes stand where holiday decorations go when a season is on.
	// Markers where the game spawns clutter, labelled for its level designers
	internal override bool IsMarkerText( string text ) => text.StartsWith( "CLUTTER", StringComparison.Ordinal );
	// Decontamination gas fills the zone only when it's being sealed.
	internal override bool IsEventEffect( SceneNode node ) => node.Components.Any( c => c.Class == ClassId.MonoBehaviour
		&& ScriptData.Read( c ).Name == "DecontaminationGas" );

	internal override bool IsPlaceholder( SceneNode node ) => node.Name.Contains( "Seasonal", StringComparison.Ordinal );

	// The facility's zones each have an exposure volume that adapts between two limits, in EV100. Rooms are dim enough that
	// it sits at the lower one: -0.5 in Light Containment and Entrance, 0 in Heavy Containment, half a stop darker. Outside,
	// it adapts between -1 and 1.5. Screenshots of the street at night match it at 0, since the street lamps light only
	// narrow pools.
	static float? ExposureLimit( string map ) =>
		map.StartsWith( "HCZ_", StringComparison.Ordinal ) ? 0
		: map.StartsWith( "LCZ_", StringComparison.Ordinal ) || map.StartsWith( "EZ_", StringComparison.Ordinal ) ? -0.5f
		: IsSurface( map ) ? 0
		: null;

	static bool IsSurface( string map ) => map.StartsWith( "SurfaceZone_", StringComparison.Ordinal );

	// The surface's sky, as seen through its fog and graded: a dark teal, measured from screenshots of the game at night.
	static readonly Color SurfaceSky = new Color( 6 / 255f, 19 / 255f, 20 / 255f ).ToLinear();

	// Its volume grades the image: blue shadows, and a gamma and gain that take some red out.
	static readonly Grading SurfaceGrading = new(
		Shadows: new( 0.92f, 0.96f, 1, 0 ), Midtones: new( 1, 1, 1, 0.0079f ), Highlights: new( 1, 1, 1, 0.1772f ),
		Limits: new( 0, 0.25f, 0.55f, 1 ),
		Lift: Unity.Grading.Neutral, Gamma: new( 0.97f, 1, 0.984f, -0.0361f ), Gain: new( 0.98f, 0.9973f, 1, -0.0226f ) );

	// Each zone's volume grades the image as well, by its shadows, midtones and highlights over the pipeline's own limits.
	// Heavy Containment's is browner, with a gamma and gain that deepen its shadows; Light Containment's tints its shadows
	// blue, and Entrance's lifts its midtones and highlights.
	static readonly Vector4 DefaultLimits = new( 0, 0.3f, 0.55f, 1 );

	static readonly Grading HeavyGrading = new(
		Shadows: new( 1, 0.9831f, 0.9158f, -0.0093f ), Midtones: new( 0.9787f, 0.9921f, 1, 0.0185f ), Highlights: new( 0.9737f, 0.9883f, 1, 0 ),
		Limits: DefaultLimits,
		Lift: Unity.Grading.Neutral, Gamma: new( 1, 1, 1, -0.0371f ), Gain: new( 1, 1, 1, 0.0371f ) );

	static readonly Grading LightGrading = new(
		Shadows: new( 0.9073f, 0.9841f, 1, 0 ), Midtones: Unity.Grading.Neutral, Highlights: Unity.Grading.Neutral,
		Limits: DefaultLimits,
		Lift: Unity.Grading.Neutral, Gamma: Unity.Grading.Neutral, Gain: Unity.Grading.Neutral );

	static readonly Grading EntranceGrading = new(
		Shadows: new( 0.9518f, 0.9357f, 1, -0.0479f ), Midtones: new( 1, 1, 1, 0.0442f ), Highlights: new( 1, 1, 1, 0.1283f ),
		Limits: DefaultLimits,
		Lift: Unity.Grading.Neutral, Gamma: Unity.Grading.Neutral, Gain: Unity.Grading.Neutral );

	internal override Grading Grading( string map ) =>
		IsSurface( map ) ? SurfaceGrading
		: map.StartsWith( "HCZ_", StringComparison.Ordinal ) ? HeavyGrading
		: map.StartsWith( "LCZ_", StringComparison.Ordinal ) ? LightGrading
		: map.StartsWith( "EZ_", StringComparison.Ordinal ) ? EntranceGrading
		: null;

	// The default volume, under every zone's, darkens the corners with a black vignette, stretched with the screen.
	internal override (float Intensity, float Smoothness, float Roundness, bool Rounded, Vector2 Center, Color Color)? Vignette( string map ) =>
		ExposureLimit( map ) is not null ? (0.3f, 0.2f, 1, false, new Vector2( 0.5f, 0.5f ), Color.Black) : null;

	// Its screen space occlusion is half a metre across. It darkens direct light at full strength too, which ours can't.
	internal override (float Intensity, float Radius)? AmbientOcclusion => (1, 0.5f);
	// Every volume in the game, the default under the zones' included, tonemaps with the neutral curve.
	internal override Tonemap Tonemapping( string map ) => Tonemap.Neutral;

	// The surface has baked probes (SurfaceZone_ArtPass_BakedProbes, baked 300 metres up, where the map generator puts it), but
	// they're left out. In the game they only light moving things: walls and ground take lightmaps, which hold the lamps'
	// bounce and are close to black away from them. Spread over the street, the probes' neutral bounce washed out its teal.

	// Its fog is the sky's colour times a tint of about 2.8, with a mean free path of 50 m. It's volumetric for the first 15 m,
	// scattering light evenly, so the lamps shine through it in shafts. It covers the sky as if that were 100 m away.
	const float FogTint = 2.8f, MeanFreePath = 50, SkyDistance = 100, VolumetricDistance = 15;

	// Through that much fog, the sky shows as a share of itself plus a share of the fog beyond the volumetric part.
	static readonly float SkyThroughFog = MathF.Exp( -SkyDistance / MeanFreePath )
		+ MathF.Exp( -VolumetricDistance / MeanFreePath ) * (1 - MathF.Exp( -(SkyDistance - VolumetricDistance) / MeanFreePath )) * FogTint;

	// The sky itself, before its fog and grading.
	static Color SkyAboveFog
	{
		get
		{
			var seen = SurfaceGrading.Invert( new Vector3( SurfaceSky.r, SurfaceSky.g, SurfaceSky.b ) ) * (1 / SkyThroughFog);
			return new Color( seen.x, seen.y, seen.z );
		}
	}

	internal override (Color Color, float MeanFreePath, float SkyDistance, float VolumetricDistance, float Anisotropy)? Fog( string map ) =>
		IsSurface( map ) ? ((SkyAboveFog * FogTint).WithAlpha( 1 ), MeanFreePath, SkyDistance, VolumetricDistance, 0) : null;

	// Physical light times the camera's exposure, 1 / (1.2 * 2^EV100). High definition diffuse lighting divides by π and
	// ours doesn't, so that's the constant. It matches Light Containment to screenshots of the game at its default
	// brightness setting; any other setting adds a gamma and gain of the player's own after tonemapping.
	const float Calibration = 1 / MathF.PI;

	internal override float LightScale( string map ) =>
		ExposureLimit( map ) is { } ev ? Exposure( ev ) : 1 / 15f;

	static float Exposure( float ev ) => Calibration / (1.2f * MathF.Pow( 2, ev ));

	// Emission is scaled by the exposure as lights are, without the 1/π. Materials are shared between zones, so they're all
	// exposed as in Light Containment and Entrance, which makes Heavy Containment's glow a little brighter than it is.
	internal override float? EmissionScale => MathF.PI * Exposure( -0.5f );

	// Probes reflect the radiance in their cubemaps, exposed like emission, without the 1/π. The surface's were captured
	// without its night sky, and at full strength they light its dark ground grey; a quarter matches screenshots.
	internal override float ProbeScale( string map ) =>
		ExposureLimit( map ) is { } ev ? MathF.PI * Exposure( ev ) * (IsSurface( map ) ? SurfaceReflections : 1) : 1;

	const float SurfaceReflections = 0.25f;

	// The default volume blooms the whole image, without a threshold, mixing in 2^0.2 - 1 of the blur. Heavy Containment's own
	// blooms more, but only what's brighter once exposed than 3 as a gamma colour, with a knee of half that.
	internal override (float Strength, float Scatter, float Threshold, float SoftKnee)? Bloom( string map )
	{
		if ( map.StartsWith( "HCZ_", StringComparison.Ordinal ) )
			return (MathF.Pow( 2, 0.707f ) - 1, 0.73f, MathF.Pow( (3 + 0.055f) / 1.055f, 2.4f ) * MathF.PI * Calibration, 0.5f);
		return ExposureLimit( map ) is not null ? (MathF.Pow( 2, 0.2f ) - 1, 0.7f, 0, 0) : null;
	}

	/// <summary>
	/// The game joins rooms with connectors, such as doors, open hallways and clutter, spawned where two rooms' connector
	/// spawn points meet. A room on its own gets its spawn points' likeliest connector: a simple spawn point's first type,
	/// an advanced one's type with the best chance.
	/// <para>
	/// Structures, such as lockers, pedestals and generators, are dealt out over the facility's structure spawn points,
	/// each taking a type it's compatible with. A room on its own gets its spawn points' first type, as the first of that type's templates.
	/// </para>
	/// </summary>
	internal override IEnumerable<ObjectRef> SpawnedAt( SceneNode node )
	{
		foreach ( var component in node.Components )
		{
			if ( component.Class != ClassId.MonoBehaviour ) continue;
			var script = ScriptData.Read( component );
			var prefab = script.Name switch
			{
				"SimpleRoomConnectorSpawnpoint" => Connectors.GetValueOrDefault( SimpleConnector( script.Fields ) ?? -1 ),
				"AdvancedRoomConnectorSpawnpoint" => Connectors.GetValueOrDefault( LikeliestConnector( script.Fields ) ?? -1 ),
				"StructureSpawnpoint" => Structures.GetValueOrDefault( script.Fields.Count( 4 ) > 0 ? script.Fields.Int32() : -1 ),
				_ => default
			};
			if ( !prefab.IsNull ) yield return prefab;
		}
	}

	// A small door in a wide corridor walls off the rest of the opening, a wall for each room's side, which the connector
	// turns on as it spawns. Rooms are meant to be joined, so both are shown.
	internal override bool IsShown( SceneNode node ) => node.IsActive || node.Parent is { } parent && WallsOf( parent ).Contains( node.Object );

	// The walls stand on the connector's spawn point, which can be a few centimetres over the floor. In the game the next
	// room's floor shows under them; here the void would, so a dark sill fills the seam, set back between the two walls.
	internal override IEnumerable<(Vector3 Center, Vector3 Size, Color Color)> FillersAt( SceneNode node )
	{
		if ( WallsOf( node ).Length == 0 ) yield break;
		yield return (new Vector3( 0, -0.1f, 0 ), new Vector3( 4.43f, 0.2f, 0.12f ), new Color( 0.1f, 0.095f, 0.09f ));
	}

	static ObjectRef[] WallsOf( SceneNode connector )
	{
		foreach ( var component in connector.Components )
		{
			if ( component.Class != ClassId.MonoBehaviour ) continue;
			var script = ScriptData.Read( component );
			if ( script.Name != "WallableSmallNodeRoomConnector" ) continue;
			script.Fields.Skip( 56 ); // sync settings, type, and where it looks for each room's wall
			return [script.Fields.Reference(), script.Fields.Reference()];
		}
		return [];
	}

	// Both spawn points start with a name tag and two priorities. Connector types are single bytes.
	static byte[] ConnectorTypes( ObjectReader fields )
	{
		var types = fields.Take( fields.Count() ).ToArray();
		fields.Align();
		return types;
	}

	static int? SimpleConnector( ObjectReader fields )
	{
		fields.SkipBytes(); // name tag
		fields.Skip( 8 ); // priorities
		return ConnectorTypes( fields ) is [var first, ..] ? first : null;
	}

	static int? LikeliestConnector( ObjectReader fields )
	{
		fields.SkipBytes(); // name tag
		fields.Skip( 8 ); // priorities
		int? best = null;
		float chance = 0;
		for ( int i = fields.Count( 8 ); i > 0; i-- )
		{
			float share = fields.Single();
			var types = ConnectorTypes( fields );
			// A pair's chance is shared between its types.
			if ( types.Length > 0 && share / types.Length > chance ) (best, chance) = (types[0], share / types.Length);
		}
		return best;
	}

	/// <summary>
	/// Connector prefabs by type, from the distributor's settings: doors, open hallways and clutter. A connector's spawn data
	/// starts with its type.
	/// </summary>
	Dictionary<int, ObjectRef> Connectors
	{
		get
		{
			if ( connectors is not null && connectorsData == Data ) return connectors;
			connectorsData = Data;
			connectors = [];
			foreach ( var asset in Data.File( "resources.assets" ).All( ClassId.MonoBehaviour ) )
			{
				var settings = ScriptData.Read( asset );
				if ( settings.Name != "RoomConnectorDistributorSettings" ) continue;
				foreach ( var template in settings.Fields.References() )
				{
					if ( template.IsNull ) continue;
					var fields = ScriptData.Read( template ).Fields;
					fields.Skip( 12 ); // network sync settings
					connectors.TryAdd( fields.Byte(), template.Open().Reference() );
				}
			}
			return connectors;
		}
	}

	Dictionary<int, ObjectRef> connectors;
	UnityData connectorsData;

	/// <summary>
	/// The facility plays a loop for the zone the camera is in, and the player's own ambience: a clip picked at random
	/// every so often. Both are heard from nowhere in particular.
	/// </summary>
	internal override IEnumerable<Ambience> AmbienceOf( SceneNode room )
	{
		var identifiers = room.Components.Where( c => c.Class == ClassId.MonoBehaviour ).Select( ScriptData.Read )
			.Where( s => s.Name is "RoomIdentifier" or "MultiLevelRoomIdentifier" ).Take( 1 );
		foreach ( var identifier in identifiers )
		{
			identifier.Fields.Skip( 8 ); // shape and name
			if ( ZoneLoops.TryGetValue( identifier.Fields.Int32(), out var loop ) ) yield return loop;
		}
		if ( PlayerAmbience is { } random ) yield return random;
	}

	/// <summary>Each zone's loop, from the facility scene's soundtrack. The game sets its source's volume to the zone's scale once it has faded in.</summary>
	Dictionary<int, Ambience> ZoneLoops
	{
		get
		{
			if ( zoneLoops is not null && ambienceData == Data ) return zoneLoops;
			ReadAmbience();
			return zoneLoops;
		}
	}

	Ambience? PlayerAmbience
	{
		get
		{
			if ( zoneLoops is null || ambienceData != Data ) ReadAmbience();
			return playerAmbience;
		}
	}

	void ReadAmbience()
	{
		ambienceData = Data;
		zoneLoops = [];
		playerAmbience = null;
		var facility = Level( "Facility" );
		foreach ( var component in facility?.All( ClassId.MonoBehaviour ) ?? [] )
		{
			var script = ScriptData.Read( component );
			if ( script.Name != "ZoneAmbientSoundtrack" ) continue;
			var fields = script.Fields;
			fields.Skip( 12 ); // fade in, fade out and crossfade speeds
			for ( int i = fields.Count( 20 ); i > 0; i-- )
			{
				int zone = fields.Int32();
				var source = fields.Reference();
				float scale = fields.Single();
				if ( !source.IsNull && AudioSourceData.Read( source ).Clip is { IsNull: false } clip ) zoneLoops.TryAdd( zone, new( [clip], scale ) );
			}
			break;
		}

		foreach ( var component in Data.File( "resources.assets" ).All( ClassId.MonoBehaviour ) )
		{
			var script = ScriptData.Read( component );
			if ( script.Name != "AmbientSoundPlayer" ) continue;
			var fields = script.Fields;
			fields.Skip( 12 ); // network sync settings
			var prefab = fields.Reference();
			int min = fields.Int32(), max = fields.Int32();
			var clips = new List<(ObjectRef Clip, bool Repeatable)>();
			for ( int i = fields.Count( 28 ); i > 0; i-- )
			{
				var clip = fields.Reference();
				bool repeatable = fields.Bool();
				fields.Align();
				fields.Skip( 12 ); // 3D, played, index
				if ( !clip.IsNull ) clips.Add( (clip, repeatable) );
			}
			var source = prefab.Class == ClassId.GameObject ? new SceneNode( prefab ).Component( ClassId.AudioSource ) : prefab;
			float volume = source.IsNull ? 1 : AudioSourceData.Read( source ).Volume;
			// The first clip comes ten seconds into the round; those that aren't repeatable play once in it.
			playerAmbience = new( [.. clips.Select( c => c.Clip )], volume, min, max, 10, [.. clips.Select( c => !c.Repeatable )] );
			break;
		}
	}

	Dictionary<int, Ambience> zoneLoops;
	Ambience? playerAmbience;
	UnityData ambienceData;

	/// <summary>
	/// The game's <c>SpatialWaterfall</c> switches between a waterfall's sounds as the camera moves: its normal sources inside
	/// a box around it, its muffled one heard through the doors beyond.
	/// </summary>
	internal override void AddScript( SceneNode node, ScriptData script, Func<GameObject> place, IReadOnlyDictionary<ObjectRef, SoundPointComponent[]> sounds )
	{
		if ( script.Name != "SpatialWaterfall" ) return;
		var fields = script.Fields;
		float full = fields.Single(), silent = fields.Single();
		fields.Skip( 12 ); // room whose doors it's heard through
		var normal = fields.References();
		var muffled = fields.Reference();
		var waterfall = place().AddComponent<SpatialWaterfall>();
		waterfall.FullVolumeArea = full;
		waterfall.SilentArea = silent;
		waterfall.Normal = [.. normal.SelectMany( source => sounds.GetValueOrDefault( source ) ?? [] )];
		waterfall.Muffled = [.. sounds.GetValueOrDefault( muffled ) ?? []];
	}

	/// <summary>
	/// Structure prefabs by type, from the distributor's settings: the first template of each type. A structure's spawn data
	/// starts with its type.
	/// </summary>
	Dictionary<int, ObjectRef> Structures
	{
		get
		{
			if ( structures is not null && structuresData == Data ) return structures;
			structuresData = Data;
			structures = [];
			foreach ( var asset in Data.File( "resources.assets" ).All( ClassId.MonoBehaviour ) )
			{
				var settings = ScriptData.Read( asset );
				if ( settings.Name != "SpawnablesDistributorSettings" ) continue;
				settings.Fields.Skip( 8 ); // spawner and unfreeze delays
				foreach ( var template in settings.Fields.References() )
				{
					if ( template.IsNull ) continue;
					var fields = ScriptData.Read( template ).Fields;
					fields.Skip( 12 ); // network sync settings
					structures.TryAdd( fields.Int32(), template.Open().Reference() );
				}
			}
			return structures;
		}
	}

	Dictionary<int, ObjectRef> structures;
	UnityData structuresData;

	// The high definition pipeline draws its sky from volumes, and the facility's is black. The rooms' render settings name no
	// sky, so without one the camera's clear colour would show through doorways and gaps.
	internal override void ConfigureSky( GameObject sky, RenderSettingsData settings )
	{
		if ( sky.Components.Get<SkyBox2D>() is not null ) return;
		var black = sky.AddComponent<SkyBox2D>();
		black.SkyMaterial = Material.Load( "materials/skybox/skybox_dark_01.vmat" );
		black.Tint = Color.Black;
		black.SkyIndirectLighting = false;
	}

	// In the facility, ambient light comes from a gradient sky on the player whose colours are all black, and rooms have no
	// lightmaps: what no lamp reaches is dark. Elsewhere, keep a little light so nothing is black.
	internal override Color Ambient( RenderSettingsData settings, string map )
	{
		if ( IsSurface( map ) ) return SurfaceAmbient;
		if ( ExposureLimit( map ) is not null ) return Color.Black;
		var ambient = base.Ambient( settings, map );
		return new( MathF.Max( ambient.r, 0.08f ), MathF.Max( ambient.g, 0.08f ), MathF.Max( ambient.b, 0.09f ) );
	}

	// Outside, everything is lit by the night sky as well as the lamps, a teal light that's all there is where they don't
	// reach. None of the game's baked light has it, so it's added at runtime. Fitted to screenshots of the street and the
	// curve, it's 3.5 times as bright as the fog's colour.
	static Color SurfaceAmbient => (SkyAboveFog * FogTint * SkyLight).WithAlpha( 1 );

	const float SkyLight = 3.5f;

	internal override ParticleLook ParticleLook( MaterialData data )
	{
		var look = base.ParticleLook( data );
		// Only the high definition pipeline's own shaders take its fog: the built-in particle shaders it still
		// draws, which have no surface type, show through it, as do the particle graphs set to ignore it.
		bool fog = look.Fog && data.Floats.ContainsKey( "_SurfaceType" ) && data.Float( "_IGNOREGLOBALFOG" ) == 0;
		return look with { Fog = fog };
	}

	internal override Material CreateMaterial( string path, MaterialData data )
	{
		if ( ShaderName( data.Shader ) is "Shader Graphs/WVFX_WaterShader fixed" or "Shader Graphs/VFX_HeatWave_Fresnel" ) return FallingWater( path, data );
		if ( ShaderName( data.Shader ) == "Shader Graphs/VFX_WaterSurface" ) return StandingWater( path, data );
		var material = base.CreateMaterial( path, data );
		if ( ShaderName( data.Shader ) == "Shader Graphs/VFX_953" ) Glow( material, data, "_PrimaryColor" );
		if ( !data.Texture( "_RChannel_BaseColor" ).IsNull ) PaintLayers( material, data );
		var shader = ShaderName( data.Shader );
		// Buttons, screens and diodes pulse between two colours, in nits like high definition emission. Diodes have no
		// emission map, and tile by nothing to take a single colour from their textures' corner.
		if ( shader == "Shader Graphs/PulseEmission" && EmissionScale is { } scale )
		{
			material.SetTexture( this, "g_tEmission", data, "_EmissionMap" );
			var first = data.Color( "_FirstColor", Color.White );
			var second = data.Color( "_SecondColor", first );
			material.Set( "g_vEmissionColor", first.ToVector() * scale );
			material.Set( "g_bPulse", true );
			material.Set( "g_vPulseColor", second.ToVector() * scale );
			material.Set( "g_flPulseFrequency", data.Float( "_Frequency", 0 ) );
			var tiling = data.Color( "_TillingOffset", new Color( 1, 1, 0, 0 ) );
			material.Set( "g_vTexCoordTransform", new Vector4( tiling.r, tiling.g, tiling.b, tiling.a ) );
		}
		// Characters' smoothness is scaled, and nearly none without their mask (which still gives occlusion when it's off), and
		// their emission is a colour in nits over a map.
		if ( shader == "Shader Graphs/CharacterModel" ) Character( material, data );
		// Skin is as metallic as its material says, not its mask, whose red is unused.
		if ( shader == "Shader Graphs/SubsurfaceScattering" )
		{
			float metal = data.Float( "_Metallic" );
			material.Set( "g_vMaskRemap", new Vector4( metal, metal, data.Float( "_SmoothnessRemapMin" ), data.Float( "_SmoothnessRemapMax", 1 ) ) );
		}
		// A plain glowing panel: its colour is scaled by the glow's strength too, which leaves it white.
		if ( shader == "Shader Graphs/Misc_AdjustableLightEmission" )
		{
			var albedo = data.Color( "_Albedo", Color.White ).ToLinear();
			float intensity = data.Float( "_Emission_Intensity", 1 );
			var surface = new Vector3( albedo.x, albedo.y, albedo.z ) * (data.Float( "_Use_Seperate_Albedo_Intensity" ) != 0 ? data.Float( "_Seperate_Albedo_Intensity", 1 ) : intensity);
			var glow = data.Float( "_Albedo_And_Emission_Are_Same" ) != 0 ? albedo : data.Color( "_Emission", Color.Black ).ToLinear();
			material.Set( "g_tColor", Texture.White );
			material.Set( "g_vMainColor", new Vector4( Math.Min( surface.x, 1 ), Math.Min( surface.y, 1 ), Math.Min( surface.z, 1 ), 1 ) );
			material.Set( "g_flMetalness", data.Float( "_Metallic" ) );
			material.Set( "g_flRoughness", 1 - data.Float( "_Smoothness" ) );
			material.Set( "g_tEmission", Texture.White );
			material.Set( "g_vEmissionColor", new Vector3( glow.x, glow.y, glow.z ) * intensity * (EmissionScale ?? 1) );
		}
		if ( shader == "Shader Graphs/Parallax" ) Parallax( material, data );
		if ( shader == "Shader Graphs/Nuke_side_panel_v2" ) NukePanel( material, data );
		if ( shader == "Shader Graphs/CASSIE_Lit_Light" ) CassieStrip( material, data );
		if ( shader == "Shader Graphs/PDRot" ) PocketRot( material, data );
		if ( shader == "Shader Graphs/PDRot_VTX" ) PocketWorld( material, data );
		if ( shader == "Shader Graphs/SZ_Foliage" ) Foliage( material, data );
		if ( shader == "Shader Graphs/SnowPile" ) SnowPile( material, data );
		if ( shader == "Shader Graphs/CASSIE_Button" )
		{
			material.Set( "g_bCassieButton", true );
			material.Set( "g_vEmissionColor", Vector3.One * (EmissionScale ?? 1) );
		}
		// Heavy Containment's concrete walls triple their normal map's slope, a constant in the graph.
		if ( shader == "Shader Graphs/Concrete_shader" ) material.Set( "g_flNormalStrength", 3f );
		// Barrels are painted where their colour texture's alpha is, and not on their caps.
		if ( shader == "Shader Graphs/Atlas_Barrel" && data.Colors.TryGetValue( "_Barrel_Color", out var paint ) )
		{
			var linear = paint.WithAlpha( 1 ).ToLinear();
			material.Set( "g_bTintMasked", true );
			material.Set( "g_vTintColor", new Vector3( linear.x, linear.y, linear.z ) );
		}
		// Canisters are painted where their mask's red and their red vertex colour are; the rest is bare metal.
		if ( shader == "Shader Graphs/Canister" && data.Colors.TryGetValue( "_Canister_color", out var canister ) )
		{
			var linear = canister.WithAlpha( 1 ).ToLinear();
			material.Set( "g_bTintPainted", true );
			material.Set( "g_vTintColor", new Vector3( linear.x, linear.y, linear.z ) );
			material.Set( "g_flPaintContrast", data.Float( "_Roughness_contrast", 1 ) );
		}
		// Cables take their vertex colour on the sheath and a colour of their own on the rings.
		if ( shader == "Shader Graphs/Cabletray" )
		{
			var rings = data.Color( "_CableColor_Rings", Color.White ).WithAlpha( 1 ).ToLinear();
			material.Set( "g_bTintCable", true );
			material.Set( "g_vTintColor", new Vector3( rings.x, rings.y, rings.z ) );
			material.Set( "g_flPaintContrast", data.Float( "_Roughness_contrast", 1 ) );
		}
		// Brushed metal props are tinted (brass, say), and tile their textures by a scale of their own.
		if ( shader == "Shader Graphs/Tile_BrushedSteel" )
		{
			material.Set( "g_vMainColor", data.Color( "_Tint_Colour", Color.White ).WithAlpha( 1 ).ToLinear() );
			if ( data.Colors.TryGetValue( "_TIling", out var tiling ) )
				material.Set( "g_vTexCoordTransform", new Vector4( tiling.r, tiling.g, 0, 0 ) );
		}
		if ( ShaderName( data.Shader ).StartsWith( "Shader Graphs/Tint_Shader" ) && data.Colors.TryGetValue( "_Color_Overlay", out var tint ) )
		{
			var linear = tint.WithAlpha( 1 ).ToLinear();
			material.Set( "g_bTinted", true );
			material.Set( "g_vTintColor", new Vector3( linear.x, linear.y, linear.z ) );
			// The cut-out variant (steel beams) multiplies its tint in, and has no occlusion.
			if ( ShaderName( data.Shader ) == "Shader Graphs/Tint_Shader_with_Alpha" )
			{
				material.Set( "g_bTintMultiply", true );
				material.Set( "g_vOcclusionRemap", new Vector2( 1, 1 ) );
			}
			// The road lines' decal multiplies it in, and lays down colour only: the paint isn't metal.
			if ( ShaderName( data.Shader ) == "Shader Graphs/Tint_Shader_Decal" )
			{
				material.Set( "g_bTintMultiply", true );
				material.Set( "g_vMaskRemap", new Vector4( 0, 0, 0, 1 ) );
			}
		}
		// Signs (and the surface monument, the same graph) are tinted the same way, though only partly, and brightened after.
		if ( shader is "Shader Graphs/Atlas_ExteriorSign" or "Shader Graphs/Atlas_SZMonument" )
		{
			var linear = data.Color( "_Tint_Colour", Color.White ).WithAlpha( 1 ).ToLinear();
			material.Set( "g_bTinted", true );
			material.Set( "g_vTintColor", new Vector3( linear.x, linear.y, linear.z ) );
			material.Set( "g_flTintOpacity", data.Float( "_Tint_Opacity", 1 ) );
			material.Set( "g_vMainColor", new Vector4( Vector3.One * data.Float( "_Base_Colour_Boost", 1 ), 1 ) );
		}
		// Painted plaster is the same graph as the lobby tiles (worn plaster for cracked), only double-sided.
		if ( shader is "Shader Graphs/Tile_LobbyTiles_VertBlend" or "Shader Graphs/Tile_PaintedPlaster" ) LobbyTiles( material, data );
		// Snow tyre tracks fade by their vertex colour, through a smoothstep between two edges.
		if ( shader == "Shader Graphs/Decal_Snow_TireTracks" )
		{
			material.Set( "g_bOpacityRamped", true );
			material.Set( "g_vOpacityRamp", new Vector2( data.Float( "_In" ), data.Float( "_Out", 1 ) ) );
			material.Set( "g_vMainColor", Color.White.WithAlpha( data.Float( "_Global_Opacity", 1 ) ) );
		}
		// Snow mounds are projected from the world's axes, and their third texture is a glitter mask, not a mask map.
		if ( shader == "Shader Graphs/Snow_Triplanar" )
		{
			const string Node = "_Texture_1_Texture2D";
			material.Set( "g_bSnowTriplanar", true );
			material.Set( "g_bHasMask", false );
			material.SetTexture( this, "g_tColor", data, "_Triplanar_283ec025dc1848329416d93ee2016734" + Node );
			material.SetTexture( this, "g_tNormal", data, "_Triplanar_aabbd818c1af493eaa8e2ba695c591f9" + Node );
			material.SetTexture( this, "g_tSnowGlitter", data, "_Triplanar_90c1950087b04408908dbe0b514808d1" + Node );
			material.Set( "g_flNormalStrength", data.Float( "_Normal" ) );
		}
		// Crates and pallets show their own stretch of the planks, stained their own shade, by where they are.
		if ( shader == "Shader Graphs/Atlas_Wood_Random" ) material.Set( "g_bWoodRandom", true );
		// SCP-127's tank: clear water, 5% of a pale cream, that mirrors what's around it at full strength. Its ripple normal is
		// squared and scaled by 0.028, which leaves it flat, and its distortion settings have no pass that reads them.
		if ( shader == "Shader Graphs/Water" )
		{
			material.SetFeature( "F_PREMULTIPLIED", 1 );
			material.Set( "g_vMainColor", new Color( 0.726f, 0.681f, 0.517f, 0.05f ) );
			material.Set( "g_tColor", Texture.White );
			material.Set( "g_tNormal", Texture.White );
			material.Set( "g_flNormalStrength", 0f );
			material.Set( "g_flMetalness", 0f );
			material.Set( "g_flRoughness", 0f );
		}
		if ( shader == "Shader Graphs/Snow_Shader" ) Snow( material, data );
		// The pits fade to their colour with depth, and glow by their emission, which the depth fades in too. Most fade
		// in over a short way from the camera. The pocket dimension's fills a cube from its middle down, and its colour
		// fades out with distance.
		if ( ShaderName( data.Shader ).StartsWith( "Shader Graphs/VFX_EndlessPit" ) )
		{
			bool cube = ShaderName( data.Shader ) == "Shader Graphs/VFX_EndlessPit_PD";
			var fog = data.Color( "_Color", Color.Black ).WithAlpha( 1 ).ToLinear();
			var glow = data.Color( "_Emission", Color.Black ).ToVector();
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.Set( "g_bUnlit", true );
			material.Set( "g_bDepthFog", true );
			material.Set( "g_bDepthFogCube", cube );
			material.Set( "g_flDepthFogScale", cube ? 1 : data.Float( "_DepthMultiplier", 1 ) );
			material.Set( "g_flDepthFogPower", data.Float( cube ? "_Power_1" : "_Power", 1 ) );
			var fade = data.Color( "_FadeDistance", Color.Transparent );
			material.Set( "g_vDepthFogFade", cube ? Vector2.Zero : new Vector2( fade.r, fade.g ) );
			float distance = data.Float( "_Distance" );
			material.Set( "g_vDepthFogDistance", cube ? new Vector2( distance, distance * (data.Float( "_DistanceMult", 1 ) - 1) ) : Vector2.Zero );
			material.Set( "g_vMainColor", fog );
			material.Set( "g_tEmission", Texture.White );
			material.Set( "g_vEmissionColor", new Vector3( glow.x, glow.y, glow.z ) * (EmissionScale ?? 1) );
		}
		// Vertex animated cloth (moved by Base's VertexAnimation) is its base colour, white where it has none (not its animation
		// textures, which the generic slots would pick), times a tint. The flag has no mask, so it's as rough as its
		// smoothness range allows.
		if ( shader.StartsWith( "SideFX/VFX_VAT" ) )
		{
			if ( data.Texture( "_BaseColorTexture" ).IsNull ) material.Set( "g_tColor", Texture.White );
			else material.SetTexture( this, "g_tColor", data, "_BaseColorTexture" );
			material.Set( "g_vMainColor", data.Color( "_Color_Multiplier", Color.White ).WithAlpha( 1 ).ToLinear() );
			if ( data.Texture( "_MaskMap" ).IsNull && data.Colors.TryGetValue( "_Roughness_Remap", out var smoothness ) )
			{
				material.Set( "g_bHasMask", false );
				material.Set( "g_flRoughness", 1 - smoothness.g );
				material.Set( "g_flMetalness", data.Color( "_Metallic_Remap", Color.Black ).g );
			}
		}
		// Light shafts glow by their colour, in nits, faded by how they face the view, noise, the scene behind and distance.
		if ( shader == "Shader Graphs/Volumetric_shader" )
		{
			var glow = data.Color( "_Color", Color.White ).WithAlpha( 1 ).ToLinear();
			material.SetFeature( "F_TRANSLUCENT", 1 );
			material.Set( "g_bUnlit", true );
			material.Set( "g_bLightShaft", true );
			material.SetTexture( this, "g_tShaftNoise", data, "_Texture2DAsset_023f49b7d3b748c68a57cfe8e0a01741_Out_0_Texture2D" );
			material.Set( "g_flShaftIntensity", Math.Clamp( data.Float( "_Intensity", 1 ), 0, 1 ) * data.Float( "_BlackoutEmissionMultiplier", 1 ) );
			material.Set( "g_flShaftFresnel", data.Float( "_Fresnel", 1 ) );
			material.Set( "g_flShaftSpeed", data.Float( "_Speed" ) );
			material.Set( "g_flShaftDepth", data.Float( "_Distance_from_camera", 1 ) );
			material.Set( "g_flShaftNear", data.Float( "_Distance" ) );
			material.Set( "g_tEmission", Texture.White );
			material.Set( "g_vEmissionColor", new Vector3( glow.x, glow.y, glow.z ) * (EmissionScale ?? 1) );
		}
		return material;
	}

	/// <summary>Waterfalls: what's behind them, tinted and moved about by scrolling noise (<c>shaders/unity/scpsl_water.shader</c>).
	/// Heat haze is the same, one-sided and faded in towards its edges.</summary>
	Material FallingWater( string path, MaterialData data )
	{
		var material = Material.Create( path, "shaders/unity/scpsl_water.shader" );
		material.SetTexture( this, "g_tNoise", data, "_Base_text" );
		material.SetTexture( this, "g_tDistortion", data, "_Distortion_text" );
		material.SetFeature( "F_TRANSLUCENT", 1 );
		bool haze = ShaderName( data.Shader ) == "Shader Graphs/VFX_HeatWave_Fresnel";
		material.SetFeature( "F_RENDER_BACKFACES", haze ? 0 : 1 );
		material.Set( "g_bFresnel", haze );
		material.Attributes.Set( FrameBufferCopy.Attribute, true );
		var tint = data.Color( "_Color", Color.White ).ToLinear();
		material.Set( "g_vTintColor", new Vector4( tint.x, tint.y, tint.z, 1 ) );
		var first = data.Color( "_Base_text_tiling", Color.White );
		var second = data.Color( "_Distortion_text_tiling", Color.White );
		material.Set( "g_vTiling", new Vector4( first.r, first.g, second.r, second.g ) );
		var scroll = data.Color( "_Scroll_Speed", Color.Transparent );
		var secondary = data.Color( "_Secondary_Scroll_Speed", Color.Transparent );
		material.Set( "g_vScrollSpeed", new Vector2( scroll.r, scroll.g ) );
		material.Set( "g_vSecondaryScrollSpeed", new Vector2( secondary.r, secondary.g ) );
		material.Set( "g_flIntensity", data.Float( "_Intensity" ) );
		return material;
	}

	/// <summary>Flooded floors: what's under them, tinted and moved about by noise (<c>shaders/unity/scpsl_watersurface.shader</c>).</summary>
	Material StandingWater( string path, MaterialData data )
	{
		var material = Material.Create( path, "shaders/unity/scpsl_watersurface.shader" );
		material.SetTexture( this, "g_tNoise", data, "_SampleTexture2D_58bd10d2cd3f4a81acb1d40f70b73f5c" );
		material.SetTexture( this, "g_tDistortion", data, "_SampleTexture2D_cd0baaeff2bc49b98f6bf404a9f8d89c" );
		material.SetFeature( "F_TRANSLUCENT", 1 );
		material.Attributes.Set( FrameBufferCopy.Attribute, true );
		var tint = data.Color( "_Color", Color.White ).ToLinear();
		material.Set( "g_vTintColor", new Vector4( tint.x, tint.y, tint.z, 1 ) );
		var scroll = data.Color( "_Speed", Color.Transparent );
		var secondary = data.Color( "_Speed_2", Color.Transparent );
		var stretch = data.Color( "_Distort_Speed", Color.Transparent );
		material.Set( "g_vScrollSpeed", new Vector2( scroll.r, scroll.g ) );
		material.Set( "g_vSecondaryScrollSpeed", new Vector2( secondary.r, secondary.g ) );
		material.Set( "g_vStretchSpeed", new Vector2( stretch.r, stretch.g ) );
		material.Set( "g_flIntensity", data.Float( "_Intensity" ) );
		material.Set( "g_flStretchIntensity", data.Float( "_Distort_Intensity" ) );
		return material;
	}

	/// <summary>
	/// The memorial plaque's decals keep masks in their colour texture: the logo in red, the lettering in green and a pattern of
	/// panels in blue, each sharpened between two edges, then coloured and as opaque as the material says. The background tiles
	/// the pattern across the plaque, and fades it out towards the middle by the alpha, which doesn't tile. Its engraving is its
	/// normal map, steepened by the material's normal strength.
	/// </summary>
	internal override (Vector2 Tiling, Func<Color32, Color32, Color32> Color, float Bumpiness)? DecalColor( MaterialData material )
	{
		if ( ShaderName( material.Shader ) != "Shader Graphs/Decal_Plaque" ) return null;
		var tiling = material.Colors.TryGetValue( "_Tiling", out var t ) ? new Vector2( t.r, t.g ) : Vector2.One;
		var colors = new[] { "_Albedo_Colour_R", "_Albedo_Colour_G", "_Albedo_Colour_B" }.Select( n => material.Color( n, Color.Black ) ).ToArray();
		var opacity = new[] { "_Albedo_Opacity_R", "_Albedo_Opacity_G", "_Albedo_Opacity_B" }.Select( n => material.Float( n ) ).ToArray();
		bool background = material.Float( "_Background" ) != 0;
		float from = material.Float( "_Albedo_Smoothstep_Edge_1" ), to = material.Float( "_Albedo_Smoothstep_Edge_2", 1 );
		float low = material.Float( "_Edge_1" ), high = material.Float( "_Edge_2", 1 );
		return (tiling, ( pixel, untiled ) =>
		{
			float fade = background ? Smoothstep( from, to, untiled.a / 255f ) : 1;
			Span<float> weight = [
				Smoothstep( low, high, pixel.r / 255f ) * opacity[0] * fade,
				Smoothstep( low, high, pixel.g / 255f ) * opacity[1] * fade,
				Smoothstep( low, high, pixel.b / 255f ) * opacity[2] * fade];
			float total = weight[0] + weight[1] + weight[2];
			if ( total <= 0 ) return new Color32( 0, 0, 0, 0 );
			float r = 0, g = 0, b = 0;
			for ( int i = 0; i < 3; i++ )
			{
				r += colors[i].r * weight[i] / total;
				g += colors[i].g * weight[i] / total;
				b += colors[i].b * weight[i] / total;
			}
			return new Color32( (byte)(r * 255), (byte)(g * 255), (byte)(b * 255), (byte)(Math.Min( total, 1 ) * 255) );
		}, material.Float( "_NormalStregnth", 1 ));
	}

	static float Smoothstep( float from, float to, float x )
	{
		float t = Math.Clamp( (x - from) / (to - from), 0, 1 );
		return t * t * (3 - 2 * t);
	}

	/// <summary>
	/// The surface zone's snow lies on whatever faces up, more of it the more it does. Its textures are in slots named after
	/// their Shader Graph nodes, so they're found by name.
	/// </summary>
	/// <summary>The surface's snow (Snow_Shader). Its textures sit in the graph's own node slots; metalness and smoothness
	/// come from its glitter mask where it has snowed, so the base has no metal.</summary>
	void Snow( Material material, MaterialData data )
	{
		const string Node = "_Texture_1_Texture2D";
		material.Set( "g_bSnowy", true );
		material.SetTexture( this, "g_tSnowColor", data, "_Triplanar_c7bdd2f17834473ebf198870f6a52016" + Node );
		material.SetTexture( this, "g_tSnowNormal", data, "_Triplanar_0f0b76e179114383811b29831e0633c6" + Node );
		material.SetTexture( this, "g_tSnowHeight", data, "_SampleTexture2D_93468913f1d04ef7ab34c649c61dd395" + Node );
		material.SetTexture( this, "g_tSnowGlitter", data, "_SampleTexture2D_645a50da4dbb4d7480cccc092b84d7ea" + Node );
		material.SetTexture( this, "g_tSnowNoise", data, "_Triplanar_99e8d0bd5c544975966011a7d92fcf79" + Node );
		material.SetTexture( this, "g_tSnowGrunge", data, "_Triplanar_623f918ea2f54b0f993c26deb65d92b1" + Node );
		material.SetTexture( this, "g_tSnowPaint", data, "_Triplanar_14c4afbb8a964cbb917c830725975eb1" + Node );
		var facing = data.Color( "_Direction_Smoothness", new Color( 0, 1, 0 ) );
		material.Set( "g_vSnowFacing", new Vector2( facing.r, facing.g ) );
		var height = data.Color( "_Remap_Smoothness", new Color( 0, 1, 0 ) );
		material.Set( "g_vSnowHeightRamp", new Vector2( height.r, height.g ) );
		material.Set( "g_flSnowHeightContrast", data.Float( "_Contrast_Height", 1 ) );
		material.Set( "g_flSnowNoiseScale", data.Float( "_Tile_Direction_Noise", 0.4f ) );
		material.Set( "g_flSnowAmount", data.Float( "_Snow_Intensity", 1 ) );
		material.Set( "g_flSnowNormalStrength", data.Float( "_Snow_Normal_Intensity", 1 ) );
		material.Set( "g_bSnowByVertexColor", data.Float( "_Vertex_Color_Mask" ) != 0 );
		material.Set( "g_vMaskRemap", new Vector4( 0, 0, data.Float( "_SmoothnessRemapMin" ), data.Float( "_SmoothnessRemapMax", 1 ) ) );
	}

	/// <summary>
	/// The concrete floors and walls paint layers on with the mesh's vertex colour: one for each of red, green and blue over
	/// the base, with a height map for where they meet. A layer without a mask or normal map of its own keeps the base's.
	/// </summary>
	void PaintLayers( Material material, MaterialData data )
	{
		material.Set( "g_bLayered", true );
		material.Set( "g_bLayerGrunge", ShaderName( data.Shader ) == "Shader Graphs/Concrete_shader_Grunge 1" );
		material.SetTexture( this, "g_tLayerHeight", data, "_Blending_Tex" );
		var edges = data.Color( "_Edge_in_and_out", new Color( 0.15f, 0.45f, 0 ) );
		material.Set( "g_vLayerEdges", new Vector2( edges.r, edges.g ) );
		string[] channels = data.Float( "_Switch_R_and_G" ) != 0 ? ["G", "R", "B"] : ["R", "G", "B"];
		string[] baseSlots = ["_BaseColorMap", "_NormalMap", "_MaskMap"];
		string[] suffixes = ["BaseColor", "NormalMap", "MaskMap"];
		string[] roles = ["Color", "Normal", "Mask"];
		var strength = new Vector3();
		for ( int layer = 0; layer < 3; layer++ )
		{
			var channel = channels[layer];
			for ( int role = 0; role < 3; role++ )
			{
				var slot = $"_{channel}Channel_{suffixes[role]}";
				material.SetTexture( this, $"g_tLayer{layer + 1}{roles[role]}", data, data.Texture( slot ).IsNull ? baseSlots[role] : slot );
			}
			strength[layer] = data.Float( $"_{channel}_Normal_Intensity", 1 );
		}
		material.Set( "g_vLayerNormalStrength", strength );
		material.Set( "g_flNormalStrength", data.Float( "_Normal_Intensity", data.Float( "_NormalScale", 1 ) ) );
	}

	/// <summary>Gate B's tunnel and the CASSIE rooms' light panels: a glowing pattern seen through the surface.</summary>
	void Parallax( Material material, MaterialData data )
	{
		material.Set( "g_bParallax", true );
		material.Set( "g_vTexCoordTransform", new Vector4( 1, 1, 0, 0 ) );
		material.SetTexture( this, "g_tColor", data, "_Color" );
		material.SetTexture( this, "g_tParallaxHeight", data, "_ParallaxMask" );
		material.SetTexture( this, "g_tParallaxMap", data, "_ParallaxMap" );
		if ( data.Textures.TryGetValue( "_ParallaxMap", out var map ) )
			material.Set( "g_vParallaxMapTransform", new Vector4( map.Scale.x, map.Scale.y, map.Offset.x, map.Offset.y ) );
		material.Set( "g_bHasMask", material.SetTexture( this, "g_tMask", data, "_Mask", null ) );
		material.Set( "g_vMaskRemap", new Vector4( 0, 1, 0, 1 ) );
		material.SetTexture( this, "g_tNormal", data, "_NormalMap" );
		material.Set( "g_flNormalStrength", data.Float( "_NormalStrenght", 1 ) );
		var tile = data.Color( "_Tile", new Color( 1, 1, 0, 0 ) );
		material.Set( "g_vParallaxTile", new Vector2( tile.r, tile.g ) );
		material.Set( "g_flParallaxOffset", data.Float( "_ParallaxOffset" ) );
		material.Set( "g_flParallaxDistortion", data.Float( "_distortionMul" ) );
		var glow = data.Color( "_EmissiveColor", Color.Black ).ToVector();
		material.Set( "g_vParallaxGlow", glow );
		bool emissive = data.Float( "_ISEMISSIVE" ) != 0 && material.SetTexture( this, "g_tEmission", data, "_Emissive", null );
		material.Set( "g_vEmissionColor", emissive ? glow * (EmissionScale ?? 1) : Vector3.Zero );
	}

	/// <summary>The lobby's floor tiles, cracked by vertex red and tinted by vertex green (sharedassets2#3606, G-buffer 4_0_10).</summary>
	void LobbyTiles( Material material, MaterialData data )
	{
		const string Node = "_Texture_1_Texture2D";
		material.Set( "g_bLobbyTiles", true );
		material.SetTexture( this, "g_tColor", data, "_SampleTexture2D_ad2f517b90c4439eb5a7423615e5a6fd" + Node );
		material.Set( "g_bHasMask", material.SetTexture( this, "g_tMask", data, "_SampleTexture2D_bd8f27b313e94d1385496125f391d897" + Node, null ) );
		material.SetTexture( this, "g_tNormal", data, "_SampleTexture2D_8c8da7c10b634ab9af41e7b8cf81e6ff" + Node );
		material.SetTexture( this, "g_tLayer1Color", data, "_SampleTexture2D_dd735d45fdc449029fcd79e7386e25a6" + Node );
		material.SetTexture( this, "g_tLayer1Mask", data, "_SampleTexture2D_2bd82c3281ed41d0ac9d5b220f92a377" + Node );
		material.SetTexture( this, "g_tLayer1Normal", data, "_SampleTexture2D_2219d9d55aa34cd8add2b8f1bda02249" + Node );
		material.SetTexture( this, "g_tLayerHeight", data, "_SampleTexture2D_0137ac4d278d4a81992d823da8117542" + Node );
		material.Set( "g_flNormalStrength", data.Float( "_Normal_Intensity", 1 ) );
		var tiling = data.Color( "_Tiling", Color.White );
		material.Set( "g_vTexCoordTransform", new Vector4( tiling.r, tiling.g, 0, 0 ) );
		var blend = data.Color( "_Alpha_Blend_Tiling", Color.White );
		material.Set( "g_vLobbyBlendTiling", new Vector2( blend.r, blend.g ) );
		var tint = data.Color( "_Tint_Colour", Color.White ).WithAlpha( 1 ).ToLinear();
		material.Set( "g_vTintColor", new Vector3( tint.x, tint.y, tint.z ) );
		material.Set( "g_flPaintContrast", data.Float( "_Tint_Contrast", 1 ) );
		material.Set( "g_vMaskRemap", new Vector4( 0, 1, 0, 1 ) );
	}

	/// <summary>The Christmas snow piles: high definition Lit in a graph node, translucent through the plants' diffusion
	/// profile, with their own thickness map. _Fade dithers them away, but every pile is at 1, which shows them whole.</summary>
	void SnowPile( Material material, MaterialData data )
	{
		const string Lit = "_HDRPLit_6ba91f6a86724818a88c3ca38f771c1d_";
		material.SetTexture( this, "g_tColor", data, Lit + "BaseColorMap_1793653899_Texture2D" );
		material.Set( "g_bHasMask", material.SetTexture( this, "g_tMask", data, Lit + "MaskMap_253529681_Texture2D", null ) );
		material.SetTexture( this, "g_tNormal", data, Lit + "NormalMap_970140622_Texture2D", Texture.White );
		material.Set( "g_bFoliage", true );
		material.Set( "g_vMaskRemap", new Vector4( 0, 0, 0, 1 ) );
		material.Set( "g_vFoliageShape", new Vector3( 0.2873f / 0.749f, 0.2873f / 0.6947f, 0.2873f / 0.2406f ) / 1.01f );
		material.Set( "g_bHasThickness", material.SetTexture( this, "g_tThickness", data, "_SampleTexture2D_3ded33aee2eb46a5808e11424245bcc3_Texture_1_Texture2D", null ) );
	}

	/// <summary>The nuke room's side panels: a plain colour, with lights that flicker in three groups.</summary>
	/// <summary>Plants: high definition's translucent material, so not metal, and lit through from behind as a thin sheet by
	/// their diffusion profile (globalgamemanagers#5091: scattering distance (0.749, 0.695, 0.241) × 1.01, thickness up to
	/// 0.287 mm, white tint). The stem's thickness also grows up its mesh.</summary>
	void Foliage( Material material, MaterialData data )
	{
		material.Set( "g_bFoliage", true );
		material.Set( "g_vMaskRemap", new Vector4( 0, 0, data.Float( "_SmoothnessRemapMin" ), data.Float( "_SmoothnessRemapMax", 1 ) ) );
		material.Set( "g_vFoliageShape", new Vector3( 0.2873f / 0.749f, 0.2873f / 0.6947f, 0.2873f / 0.2406f ) / 1.01f );
		material.Set( "g_bFoliageByHeight", data.Float( "_Object_Space_Translucency" ) != 0 );
		material.Set( "g_vFoliageHeight", new Vector2( data.Float( "_Origin" ), data.Float( "_Spread" ) ) );
	}

	void NukePanel( Material material, MaterialData data )
	{
		material.Set( "g_bNukePanel", true );
		material.Set( "g_tColor", Texture.White );
		material.Set( "g_vMainColor", data.Color( "_Base_Colour", Color.White ).WithAlpha( 1 ).ToLinear() );
		material.Set( "g_bHasMask", false );
		material.Set( "g_flMetalness", 0f );
		material.Set( "g_flRoughness", 1 - data.Float( "_Smoothness", 0.5f ) );
		material.SetTexture( this, "g_tFlickerMask", data, "_Light_Map" );
		material.SetTexture( this, "g_tEmission", data, "_Emission_Map" );
		material.Set( "g_flFlickerSpeed", data.Float( "_Light_Speed", 1 ) );
		material.Set( "g_vEmissionColor", Vector3.One * data.Float( "_Emission_Intensity", 1 ) * (EmissionScale ?? 1) );
	}

	/// <summary>CASSIE's strips of downlights, lit in a wave. The graph's nuke alarm, which turns them red and pulsing, is
	/// the game's to switch on.</summary>
	void CassieStrip( Material material, MaterialData data )
	{
		material.Set( "g_bCassieStrip", true );
		material.Set( "g_vTexCoordTransform", new Vector4( 1, 1, 0, 0 ) );
		material.Set( "g_vMainColor", Color.White );
		material.SetTexture( this, "g_tColor", data, "_SampleTexture2D_6144a2c4a9a84352b04a61c9b313c00e_Texture_1_Texture2D" );
		material.SetTexture( this, "g_tEmission", data, "_SampleTexture2D_4954bbf1b66d4b5cb6231145ffd73331_Texture_1_Texture2D" );
		material.Set( "g_vStripWave", new Vector4( data.Float( "_Frequency" ), data.Float( "_Speed" ), data.Float( "_Count", 1 ), data.Float( "_Space", 1 ) ) );
		material.Set( "g_vStripSmooth", new Vector2( data.Float( "_Smooth_In" ), data.Float( "_Smooth_out", 1 ) ) );
		var glow = data.Color( "_Color", Color.White ).WithAlpha( 1 ).ToLinear();
		material.Set( "g_vEmissionColor", new Vector3( glow.x, glow.y, glow.z ) * data.Float( "_Intensity", 1 ) * (EmissionScale ?? 1) );
	}

	/// <summary>The pocket dimension's crates, rotting into its texture.</summary>
	void PocketRot( Material material, MaterialData data )
	{
		material.Set( "g_bPocketRot", true );
		material.Set( "g_vTexCoordTransform", new Vector4( 1, 1, 0, 0 ) );
		material.Set( "g_vMainColor", Color.White );
		material.SetTexture( this, "g_tColor", data, "_Color_Red_Channel" );
		var tint = data.Color( "_ColorTint", Color.White ).WithAlpha( 1 ).ToLinear();
		material.Set( "g_vTintColor", new Vector3( tint.x, tint.y, tint.z ) );
		material.SetTexture( this, "g_tPocketTexture", data, "_PDTex_Green_Channel" );
		material.SetTexture( this, "g_tPocketBlend", data, "_Blend" );
		material.Set( "g_flPocketTile", data.Float( "_PDTexTileTP", 1 ) );
		material.Set( "g_vPocketNoise", new Vector3( data.Float( "_Noise_Scale" ), data.Float( "_Noise_Intensity" ), data.Float( "_Noise_Position" ) ) );
		material.Set( "g_vPocketRange", new Vector3( data.Float( "_Min" ), data.Float( "_Max", 1 ), data.Float( "_Cont", 1 ) ) );
		material.SetTexture( this, "g_tNormal", data, "_Normal" );
		material.Set( "g_flNormalStrength", 1f );
		material.Set( "g_bHasMask", material.SetTexture( this, "g_tMask", data, "_Mask", null ) );
		material.Set( "g_vMaskRemap", new Vector4( 0, 1, 0, 1 ) );
		material.Set( "g_vOcclusionRemap", new Vector2( 1, 1 ) );
	}

	/// <summary>The pocket dimension's walls and floor: projected along the world's axes, swelling by a scrolling texture.</summary>
	void PocketWorld( Material material, MaterialData data )
	{
		material.Set( "g_bPocketWorld", true );
		material.Set( "g_vMainColor", Color.White );
		material.SetTexture( this, "g_tColor", data, "_Color_Red_Channel" );
		material.SetTexture( this, "g_tNormal", data, "_Normal" );
		material.SetTexture( this, "g_tMask", data, "_Mask" );
		material.Set( "g_bHasMask", false );
		material.Set( "g_flNormalStrength", 0f );
		material.Set( "g_flPocketTile", data.Float( "_PDTexTileTP", 1 ) );
		material.Set( "g_flPocketSmoothness", data.Float( "_MaskSmoothMult" ) );
		material.SetTexture( this, "g_tPocketWarp", data, "_SampleTexture2DLOD_a322975d8cc248aca32558c303dede80_Texture_1_Texture2D", Texture.Black );
		material.Set( "g_vPocketWarpScale", new Vector2( data.Float( "_VTXAnimP" ), data.Float( "_GreenChannelPower", 1 ) ) );
	}

	void Character( Material material, MaterialData data )
	{
		bool masked = data.Float( "_UseMaskMap", 1 ) != 0;
		float smoothness = (masked ? 1 : 0.1f) * data.Float( "_Smoothness_Multilpier", 1 );
		material.Set( "g_vMaskRemap", new Vector4( 0, masked ? 1 : 0, 0, smoothness ) );
		material.Set( "g_flMetalness", 0f );
		material.Set( "g_flRoughness", 1 - smoothness );
		material.SetTexture( this, "g_tEmission", data, "_EmissionMap" );
		material.Set( "g_vEmissionColor", data.Color( "_Emission", Color.Black ).ToVector() * (EmissionScale ?? 1) );
	}

	/// <summary>A glow made in Shader Graph keeps its colour as a bright linear tint and its pattern in a texture of its own name.</summary>
	void Glow( Material material, MaterialData data, string tint )
	{
		var slot = data.Textures.Where( t => !t.Value.Texture.IsNull ).Select( t => t.Key ).Order().FirstOrDefault();
		if ( slot is not null )
		{
			material.SetTexture( this, "g_tColor", data, slot );
			material.SetTransform( data, slot );
		}
		var color = data.Color( tint, Color.White );
		float peak = MathF.Max( 1, MathF.Max( color.r, MathF.Max( color.g, color.b ) ) );
		material.Set( "g_vMainColor", new Vector4( color.r / peak, color.g / peak, color.b / peak, 1 ) );
	}
}
