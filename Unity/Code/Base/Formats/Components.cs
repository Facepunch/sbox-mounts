namespace Unity;

internal sealed class RendererData
{
	public ObjectRef Self { get; }
	public bool IsEnabled { get; }
	public bool CastsShadows { get; }
	public bool ShadowsOnly { get; }
	public ObjectRef[] Materials { get; }

	/// <summary>Statically batched renderers draw these submeshes of a mesh that has many objects baked into it.</summary>
	public int FirstSubMesh { get; }
	public int SubMeshCount { get; }
	public ObjectRef BatchRoot { get; }
	public bool IsBatched => SubMeshCount > 0;

	/// <summary>
	/// Which of the scene's baked lightmaps the renderer is lit by (65535 for none), and where in it: scale and offset of
	/// the second uv set.
	/// </summary>
	public int LightmapIndex { get; }
	public Vector4 LightmapPlacement { get; }
	public bool HasLightmap => LightmapIndex < 0xFFFE;

	public ObjectRef SkinnedMesh { get; }
	public ObjectRef[] Bones { get; } = [];

	/// <summary>How far each of the mesh's blend shapes is applied, by the shape's own weight scale (usually 0–100).</summary>
	public float[] BlendShapeWeights { get; } = [];

	public RendererData( ObjectRef self )
	{
		Self = self;
		var reader = self.Open();
		reader.Skip( 12 );
		IsEnabled = reader.Bool();
		byte shadows = reader.Byte();
		CastsShadows = shadows != 0;
		ShadowsOnly = shadows == 3;
		reader.Skip( self.File.Fields.RendererFlags( self.Class ) - 2 + 8 ); // flags, layer
		LightmapIndex = reader.UInt16();
		reader.Skip( 2 ); // realtime lightmap
		LightmapPlacement = new Vector4( reader.Single(), reader.Single(), reader.Single(), reader.Single() );
		reader.Skip( 16 ); // realtime placement
		Materials = reader.References();
		FirstSubMesh = reader.UInt16();
		SubMeshCount = reader.UInt16();
		BatchRoot = reader.Reference();
		if ( self.Class != ClassId.SkinnedMeshRenderer ) return;

		reader.Skip( 24 + 8 + 8 ); // probe overrides, sorting, quality, flags
		if ( self.File.Fields.HasMaskInteraction ) reader.Skip( 4 );
		SkinnedMesh = reader.Reference();
		Bones = reader.References();
		BlendShapeWeights = reader.Array( reader.Single );
	}
}

/// <summary>A collision shape in Unity's space. Only the fields of its own type are set.</summary>
internal sealed class ColliderData
{
	public ClassId Type { get; }
	public string Surface { get; }
	public bool IsSolid { get; }
	public Vector3 Center { get; set; }
	public Vector3 Size { get; }
	public float Radius { get; }
	public float Height { get; }
	public int Axis { get; }
	public bool IsConvex { get; }
	public ObjectRef Mesh { get; }

	public static bool Is( ClassId type ) =>
		type is ClassId.BoxCollider or ClassId.SphereCollider or ClassId.CapsuleCollider or ClassId.MeshCollider;

	public ColliderData( ObjectRef self )
	{
		Type = self.Class;
		var reader = self.Open();
		reader.Skip( 12 );
		var material = reader.Reference();
		Surface = material.IsNull ? null : material.Name;
		bool layers = self.File.Fields.HasLayerOverrides( Type );
		if ( layers ) reader.Skip( 12 ); // include, exclude, priority
		bool trigger = reader.Bool();
		if ( layers ) reader.Align(); // provides contacts
		IsSolid = reader.Bool() && !trigger;
		reader.Align();
		switch ( Type )
		{
			case ClassId.BoxCollider:
				Size = reader.Vector3();
				Center = reader.Vector3();
				break;
			case ClassId.SphereCollider:
				Radius = reader.Single();
				Center = reader.Vector3();
				break;
			case ClassId.CapsuleCollider:
				Radius = reader.Single();
				Height = reader.Single();
				Axis = reader.Int32();
				Center = reader.Vector3();
				break;
			case ClassId.MeshCollider:
				IsConvex = reader.Bool();
				reader.Align();
				reader.Skip( 4 ); // cooking options
				Mesh = reader.Reference();
				break;
		}
	}
}

/// <summary>
/// What a physics object hangs from: another one, or the world if there is none. It turns around <paramref name="Axis"/> between
/// the two angles of <paramref name="Twist"/>, and tilts that axis by <paramref name="Swing"/>. Those are null where it's free.
/// </summary>
internal readonly record struct JointData( ObjectRef Body, Vector3 Anchor, Vector3 Axis, Vector2? Twist, float? Swing, bool Collision, Vector3? ConnectedAnchor )
{
	const int Limited = 1, Free = 2;

	public static bool Is( ClassId type ) => type is ClassId.CharacterJoint or ClassId.ConfigurableJoint or ClassId.HingeJoint;

	public static JointData Read( ObjectRef self )
	{
		var reader = self.Open();
		reader.Skip( 12 );
		var body = reader.Reference();
		reader.Skip( 12 ); // articulation body
		Vector3 anchor = reader.Vector3(), axis = reader.Vector3();
		bool auto = reader.Bool();
		reader.Align();
		var connected = reader.Vector3();
		if ( self.Class == ClassId.HingeJoint )
		{
			reader.Skip( 32 ); // spring and motor
			bool limited = reader.Bool();
			reader.Align();
			var limits = reader.Vector2();
			reader.Skip( reader.Remaining - 12 );
			return new( body, anchor, axis, limited ? limits : null, 0, reader.Bool(), auto ? null : connected );
		}

		var secondary = reader.Vector3();
		int twists = Limited, swingsY = Limited, swingsZ = Limited;
		if ( self.Class == ClassId.ConfigurableJoint )
		{
			reader.Skip( 12 ); // translation modes
			twists = reader.Int32();
			swingsY = reader.Int32();
			swingsZ = reader.Int32();
			reader.Skip( 8 + 12 ); // linear spring and limit
		}

		float Limit( int motion )
		{
			float limit = reader.Single();
			reader.Skip( 8 ); // bounce, contact distance
			return motion == Limited ? limit : 0;
		}
		reader.Skip( 8 ); // twist spring
		var twist = new Vector2( Limit( twists ), Limit( twists ) );
		reader.Skip( 8 ); // swing spring
		float y = Limit( swingsY ), z = Limit( swingsZ );
		// A circular cone halfway between the two limits minimizes the worst angular error.
		float swing = (y + z) * 0.5f;
		if ( twists != Free && twist == Vector2.Zero && swingsY != Free && swingsZ != Free && (y > 0) != (z > 0) )
		{
			// Only one swing axis moves. Represent it exactly as a hinge.
			var hinge = y > 0 ? secondary : Vector3.Cross( axis, secondary );
			if ( !hinge.IsNearZeroLength )
			{
				axis = hinge;
				twist = new( -(y + z), y + z );
				swing = 0;
			}
		}
		reader.Skip( reader.Remaining - 12 ); // drives, projection and break thresholds
		return new( body, anchor, axis, twists == Free ? null : twist, swingsY == Free || swingsZ == Free ? null : swing,
			reader.Bool(), auto ? null : connected );
	}
}

/// <summary>A component with one of the game's own scripts. Its fields come last.</summary>
internal readonly record struct ScriptData( string Name, ObjectReader Fields, ObjectRef Script )
{
	public static ScriptData Read( ObjectRef self )
	{
		var reader = self.Open();
		reader.Skip( 12 + 4 ); // object, enabled
		var script = reader.Reference();
		reader.SkipBytes(); // name
		return new( script.IsNull ? "" : script.Name, reader, script );
	}

	/// <summary>The namespace of a script's class, as its MonoScript keeps it.</summary>
	public static string NamespaceOf( ObjectRef script )
	{
		var reader = script.Open();
		reader.SkipBytes(); // name
		reader.Skip( 4 + 16 ); // execution order, properties hash
		reader.SkipBytes(); // class name
		return reader.String();
	}
}

internal readonly record struct LightData( bool IsEnabled, int Type, Color Color, float Intensity, float Range, float SpotAngle, float InnerSpotAngle, bool HasShadows, bool IsBaked, float? Temperature = null )
{
	public const int Spot = 0, Directional = 1, Point = 2;
	public const int Punctual = -1, Rectangle = 0, Tube = 1, Disc = 2;
	const int Baked = 2;
	const string HighDefinition = "HDAdditionalLightData", Universal = "UniversalAdditionalLightData";

	/// <summary>Width and height of an area light, or a tube's length.</summary>
	public Vector2 AreaSize { get; init; }

	/// <summary>An area light's shape. Its intensity is then its luminance, in nits, over its whole surface.</summary>
	public int Shape { get; init; } = Punctual;

	/// <summary>Texture that a spot light projects, multiplying its light.</summary>
	public ObjectRef Cookie { get; init; }

	/// <summary>A high definition spot's IES profile, which multiplies its cookie: how its strength falls off away from its axis.</summary>
	public ObjectRef Ies { get; init; }

	/// <summary>A high definition point or spot light's radius, in metres: it falls off by 1/(d² + r²), not 1/d².</summary>
	public float ShapeRadius { get; init; }

	/// <summary>How near the light, in metres, something must be to cast no shadow from it.</summary>
	public float ShadowNearPlane { get; init; }

	/// <summary>Whether a high definition light's data shaped this, so its spot fades as theirs do.</summary>
	public bool IsHighDefinition { get; init; }

	/// <summary>A high definition light's dimmer, which scales its intensity.</summary>
	public float Dimmer { get; init; } = 1;

	/// <summary>Whether a high definition light lights surfaces' diffuse colour.</summary>
	public bool AffectsDiffuse { get; init; } = true;

	/// <summary>Whether a high definition light makes highlights. Fill lights often don't.</summary>
	public bool AffectsSpecular { get; init; } = true;

	/// <summary>
	/// This light with its node's high definition data: its area shape, inner cone, dimmer and IES profile. It keeps its
	/// temperature only with a scriptable pipeline's data, as the built-in pipeline ignores it by default.
	/// </summary>
	public LightData For( SceneNode node )
	{
		var light = this with { Shape = Type switch { 3 => Rectangle, 4 => Disc, 7 => Tube, _ => Punctual }, Temperature = null };
		foreach ( var component in node.Components )
		{
			if ( component.Class != ClassId.MonoBehaviour ) continue;
			var script = ScriptData.Read( component );
			if ( script.Name == Universal ) return light with { Temperature = Temperature };
			if ( script.Name != HighDefinition ) continue;
			light = light with { Temperature = Temperature };
			var fields = script.Fields;
			bool area = fields.Int32() == 1;
			fields.Skip( 4 ); // spot shape
			int shape = fields.Int32();
			if ( light.Shape == Punctual && area ) light = light with { Shape = shape };
			if ( !component.File.Fields.HasSpotPercent ) return light;
			fields.Skip( 16 ); // three settings, intensity
			float percent = fields.Single();
			// Later Unity 6 lights keep their own inner angle, and this share is -1 once it has moved there.
			light = percent is >= 0 and <= 100 ? light with { InnerSpotAngle = SpotAngle * percent / 100, IsHighDefinition = true }
				: percent == -1 ? light with { IsHighDefinition = true } : light;
			int read = 32;
			if ( component.File.Fields.LightDimmerOffset is { } dimmer )
			{
				fields.Skip( dimmer - read );
				float scale = fields.Single();
				fields.Skip( 12 ); // volumetric dimmer, fade distances
				bool diffuse = fields.Bool();
				fields.Align();
				bool specular = fields.Bool();
				fields.Align();
				light = light with { Dimmer = scale, AffectsDiffuse = diffuse, AffectsSpecular = specular };
				read = dimmer + 24;
			}
			if ( component.File.Fields.IesSpotOffset is not { } ies ) return light;
			fields.Skip( ies - read );
			return light with { Ies = fields.Reference() };
		}
		return light;
	}

	public static LightData Read( ObjectRef self )
	{
		var reader = self.Open();
		reader.Skip( 12 );
		bool enabled = reader.Bool();
		reader.Align();
		int type = reader.Int32();
		if ( self.File.Fields.HasLightShape ) reader.Skip( 4 ); // shape
		var light = new LightData( enabled, type, reader.Color(), reader.Single(), reader.Single(), reader.Single(), reader.Single(), false, false );
		reader.Skip( self.File.Fields.LightCookieSize ); // cookie size
		bool shadows = reader.Int32() != 0;
		reader.Skip( 20 ); // resolution, strength, biases
		float near = reader.Single();
		reader.Skip( 64 + 4 ); // culling matrix
		var cookie = reader.Reference();
		reader.Skip( 4 + 20 ); // halo, baking
		reader.Skip( 12 ); // flare
		reader.Skip( 12 ); // mode, masks
		bool baked = reader.Int32() == Baked;
		reader.Skip( 4 ); // shadow caster mode
		var area = reader.Vector2();
		reader.Skip( 4 ); // bounce
		float kelvin = reader.Single();
		// A light's colour can be filtered by the colour of a temperature, as lights are rated.
		bool useTemperature = reader.Bool();
		float radius = 0;
		if ( self.File.Fields.HasLightShapeRadius )
		{
			reader.Align();
			reader.Skip( 16 + 3 ); // bounding sphere override, its switch, frustum culling, force visible
			reader.Align();
			radius = reader.Single();
		}
		return light with { ShapeRadius = radius, AreaSize = area, Cookie = cookie, HasShadows = shadows, ShadowNearPlane = near, IsBaked = baked, Temperature = useTemperature && kelvin is > 1000 and < 40000 ? kelvin : null };
	}
}

/// <summary>An audio source. Its volume falls off with distance by <see cref="Rolloff"/>; <see cref="SpatialBlend"/> is the share of it
/// that does, the rest is heard the same everywhere.</summary>
internal readonly record struct AudioSourceData( bool IsEnabled, ObjectRef Clip, bool PlayOnAwake, float Volume, float Pitch, bool Loop, bool Mute,
	float MinDistance, float MaxDistance, int Rolloff, Curve RolloffCurve, float SpatialBlend )
{
	public const int Logarithmic = 0, Linear = 1, Custom = 2;

	public static AudioSourceData Read( ObjectRef self )
	{
		var reader = self.Open();
		reader.Skip( 12 );
		bool enabled = reader.Bool();
		reader.Align();
		reader.Skip( 12 ); // mixer group
		var clip = reader.Reference();
		// Unity 6 plays an audio resource instead, which may be a clip or something that picks one.
		if ( self.File.Fields.HasAudioResource && reader.Reference() is { Class: ClassId.AudioClip } resource ) clip = resource;
		bool playOnAwake = reader.Bool();
		reader.Align();
		float volume = reader.Single(), pitch = reader.Single();
		bool loop = reader.Bool(), mute = reader.Bool();
		reader.Align();
		reader.Skip( 8 ); // priority, doppler
		float min = reader.Single(), max = reader.Single();
		reader.Skip( 4 ); // stereo pan
		int rolloff = reader.Int32();
		reader.Skip( 3 ); // bypasses
		reader.Align();
		var rolloffCurve = Curve.Read( reader );
		// The spatial blend can change with distance too. Only its value up close is used.
		float blend = Curve.Read( reader ).Evaluate( 0 );
		return new( enabled, clip, playOnAwake, volume, pitch, loop, mute, min, max, rolloff, rolloffCurve, Math.Clamp( blend, 0, 1 ) );
	}
}

/// <summary>Clips heard everywhere: one after another, or one at random after each wait between the delays, in seconds.</summary>
internal readonly record struct Ambience( ObjectRef[] Clips, float Volume, float MinDelay = 0, float MaxDelay = 0, float FirstDelay = 0, bool[] Once = null )
{
	public bool IsLoop => MaxDelay <= 0 && Clips.Length == 1;
}

internal readonly record struct ReflectionProbeData( bool IsEnabled, Vector3 Size, Vector3 Center, float Intensity, float BlendDistance, bool HasParallax, int Importance, ObjectRef Texture )
{
	public static ReflectionProbeData Read( ObjectRef self )
	{
		var reader = self.Open();
		reader.Skip( 12 );
		bool enabled = reader.Bool();
		reader.Align();
		reader.Skip( 24 ); // type and refresh settings
		var size = reader.Vector3();
		var center = reader.Vector3();
		reader.Skip( 12 + 4 + 16 + 4 ); // clip planes, shadows, background, culling
		float intensity = reader.Single(), blend = reader.Single();
		reader.Bool(); // HDR
		bool parallax = reader.Bool();
		reader.Skip( 2 );
		int importance = reader.Int16();
		reader.Align();
		var custom = reader.Reference();
		var baked = reader.Reference();
		return new( enabled, size, center, intensity, blend, parallax, importance, custom.IsNull ? baked : custom );
	}

	const string HighDefinition = "HDAdditionalReflectionData";
	const int Baked = 0, Custom = 2;

	/// <summary>This probe with its node's high definition data, whose texture and brightness replace its own unless drawn live.</summary>
	public ReflectionProbeData For( SceneNode node )
	{
		foreach ( var component in node.Components )
		{
			if ( component.Class != ClassId.MonoBehaviour || component.File.Fields.ProbeSettingsOffset is not { } offset ) continue;
			var script = ScriptData.Read( component );
			if ( script.Name != HighDefinition ) continue;
			var fields = script.Fields;
			if ( fields.Remaining < offset + 856 ) return this;
			fields.Skip( offset + 16 + 4 ); // frustum, type
			int mode = fields.Int32();
			fields.Skip( 4 + 4 + 4 ); // realtime mode, time slicing, importance
			float multiplier = fields.Single();
			if ( mode is < 0 or > 2 || !float.IsFinite( multiplier ) || multiplier < 0 ) return this;
			// Weight, the rest of the lighting, influence and proxy volumes, capture camera, overrides and proxy component
			fields.Skip( 792 );
			var baked = fields.Reference();
			var custom = fields.Reference();
			return this with { Intensity = multiplier, Texture = mode switch { Baked => baked, Custom => custom, _ => Texture } };
		}
		return this;
	}
}

internal sealed class RenderSettingsData
{
	public bool HasFog { get; }
	public Color FogColor { get; }
	public bool IsLinearFog { get; }
	public float FogStart { get; }
	public float FogEnd { get; }
	public ObjectRef Skybox { get; }

	/// <summary>Ambient light on a surface that faces sideways, and what to add to it for one that faces up.</summary>
	public Vector3 Ambient { get; }
	public Vector3 AmbientUp { get; }

	public RenderSettingsData( ObjectRef self )
	{
		var reader = self.Open();
		HasFog = reader.Bool();
		reader.Align();
		FogColor = reader.Color();
		IsLinearFog = reader.Int32() == 1;
		reader.Skip( 4 ); // density
		FogStart = reader.Single();
		FogEnd = reader.Single();
		reader.Skip( 48 + 8 + 16 ); // ambient intensity and mode, shadow colour
		Skybox = reader.Reference();
		reader.Skip( 64 ); // halo, flare, sun and reflection settings
		// Nine harmonics for each colour. The first is constant, the second is along Y.
		Span<float> probe = stackalloc float[27];
		for ( int i = 0; i < probe.Length; i++ ) probe[i] = reader.Single();
		Ambient = new( probe[0] - probe[6], probe[9] - probe[15], probe[18] - probe[24] );
		AmbientUp = new( probe[1], probe[10], probe[19] );
	}
}

internal readonly record struct AnimatorData( ObjectRef Avatar, ObjectRef Controller )
{
	public static AnimatorData Read( ObjectRef self )
	{
		var reader = self.Open();
		reader.Skip( 16 ); // owner, enabled
		return new( reader.Reference(), reader.Reference() );
	}
}

/// <summary>The clips of an animator controller, and the one it starts with.</summary>
internal sealed class AnimatorControllerData
{
	public ObjectRef[] Clips { get; }
	public ObjectRef DefaultClip { get; }

	public AnimatorControllerData( ObjectRef asset )
	{
		var reader = asset.Open();
		var fields = asset.File.Fields;
		reader.SkipBytes();
		if ( fields.HasTransitionsOnStart ) reader.Skip( 4 ); // evaluate transitions on start
		reader.Skip( 4 );
		for ( int i = reader.Count(); i > 0; i-- )
		{
			reader.Skip( 20 ); // state machine, body mask
			reader.SkipArray( 8 );
			reader.Skip( 16 ); // binding and flags
		}

		int first = -1;
		int machines = reader.Count();
		for ( int i = 0; i < machines; i++ )
		{
			var states = reader.Array( () => State( reader ) );
			SkipTransitions( reader );
			for ( int j = reader.Count(); j > 0; j-- )
			{
				for ( int k = reader.Count(); k > 0; k-- )
				{
					reader.Skip( 4 );
					reader.SkipArray( 16 );
				}
				reader.Skip( 8 );
			}
			uint start = reader.UInt32();
			reader.Skip( fields.HasTransitionsOnStart ? 8 : 4 ); // synchronized layers, and whether to evaluate transitions on start
			if ( i == 0 && start < states.Length ) first = states[start];
		}

		reader.SkipArray( 12 ); // parameters and their defaults
		reader.SkipArray( 12 );
		reader.SkipArray( 16 );
		reader.SkipArray( 12 );
		reader.SkipArray( 4 );
		reader.SkipArray( 4 );
		reader.Skip( reader.Count() );
		reader.Align();
		if ( fields.HasControllerEntityIds ) reader.SkipArray( 4 ); // entity ids
		for ( int i = reader.Count(); i > 0; i-- )
		{
			reader.Skip( 4 );
			reader.SkipBytes();
		}

		Clips = reader.References();
		if ( (uint)first < Clips.Length ) DefaultClip = Clips[first];
	}

	/// <summary>Returns the index of the first clip that the state plays, or -1.</summary>
	static int State( ObjectReader reader )
	{
		SkipTransitions( reader );
		reader.SkipArray( 4 );
		int first = -1;
		for ( int tree = reader.Count(); tree > 0; tree-- )
		for ( int node = reader.Count(); node > 0; node-- )
		{
			reader.Skip( 12 );
			reader.SkipArray( 4 ); // children
			reader.SkipArray( 4 ); // thresholds
			reader.SkipArray( 8 ); // positions
			reader.SkipArray( 4 );
			reader.SkipArray( 8 );
			reader.SkipArray( 4 );
			for ( int i = reader.Count(); i > 0; i-- ) reader.SkipArray( 4 );
			reader.SkipArray( 4 );
			reader.Skip( 4 );
			int clip = reader.Int32();
			if ( first < 0 ) first = clip;
			reader.Skip( 12 ); // duration, offset, mirroring
		}
		reader.Skip( 44 ); // names, parameters, speed, flags
		return first;
	}

	static void SkipTransitions( ObjectReader reader )
	{
		for ( int i = reader.Count(); i > 0; i-- )
		{
			reader.SkipArray( 16 );
			reader.Skip( 40 );
		}
	}
}

/// <summary>A high definition decal projector, projecting its material along Z over a box of its size around its pivot.</summary>
internal readonly record struct DecalData( ObjectRef Material, Vector2 UvScale, Vector2 UvBias, bool InheritsScale, Vector3 Pivot, Vector3 Size, float Opacity )
{
	/// <summary>Whether a script is HDRP's projector. URP's has the same name, but other fields.</summary>
	public static bool IsProjector( ObjectRef script ) =>
		!script.IsNull && script.Name == "DecalProjector" && ScriptData.NamespaceOf( script ) == "UnityEngine.Rendering.HighDefinition";

	public static DecalData Read( ObjectReader reader )
	{
		reader.Skip( 4 ); // version
		var material = reader.Reference();
		reader.Skip( 16 ); // draw distance, fade scale, start and end fade angles
		Vector2 scale = reader.Vector2(), bias = reader.Vector2();
		reader.Skip( 8 ); // affects transparency, decal layers
		bool inherits = reader.Int32() == 1;
		reader.Skip( 12 );
		Vector3 pivot = reader.Vector3(), size = reader.Vector3();
		return new( material, scale, bias, inherits, pivot, size, reader.Single() );
	}
}

/// <summary>A TextMeshPro text in the world: what it says and how it's set, as the component serializes it.</summary>
internal sealed record TextData( string Text, ObjectRef Font, Color Color, float Size, int Weight, int Style, int Horizontal, int Vertical, bool AutoSize, float MaxSize )
{
	public const string Script = "TextMeshPro";

	/// <summary>Null for text this can't read: with culling listeners, or from a TextMeshPro laid out otherwise.</summary>
	public static TextData Read( ObjectReader reader )
	{
		try { return ReadFields( reader ); }
		catch ( InvalidDataException ) { return null; }
	}

	static TextData ReadFields( ObjectReader reader )
	{
		reader.Reference(); // material
		var color = reader.Color();
		reader.Skip( 4 + 16 + 4 ); // raycast target, raycast padding, maskable
		if ( reader.Int32() != 0 ) return null; // culling listeners
		var text = reader.String();
		reader.Skip( 4 ); // right to left
		var font = reader.Reference();
		reader.Reference(); // shared material
		reader.SkipArray( 12 );
		reader.Reference(); // material
		reader.SkipArray( 12 );
		reader.Skip( 4 ); // colour as bytes
		var fontColor = reader.Color();
		reader.Skip( 4 + 4 + 64 ); // vertex gradient, colour mode and gradient
		reader.Reference(); // gradient preset
		reader.Reference(); // sprites
		reader.Skip( 4 );
		reader.Reference(); // style sheet
		reader.Skip( 4 + 4 + 4 ); // style, overriding rich text colours, face colour
		float size = reader.Single();
		reader.Skip( 4 );
		int weight = reader.Int32();
		bool autoSize = reader.Bool();
		reader.Align();
		reader.Skip( 4 );
		float maxSize = reader.Single();
		int style = reader.Int32();
		int horizontal = reader.Int32();
		int vertical = reader.Int32();
		if ( size is not > 0 || !int.IsPow2( horizontal ) || horizontal > 32 || !int.IsPow2( vertical ) || vertical is < 256 or > 8192 ) return null;
		return new( text, font, new( color.r * fontColor.r, color.g * fontColor.g, color.b * fontColor.b, color.a * fontColor.a ), size, weight, style,
			horizontal, vertical, autoSize, maxSize );
	}
}
