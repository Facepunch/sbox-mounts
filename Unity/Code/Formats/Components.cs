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

	public ObjectRef SkinnedMesh { get; }
	public ObjectRef[] Bones { get; } = [];
	public float[] BlendWeights { get; } = [];

	public RendererData( ObjectRef self )
	{
		Self = self;
		var reader = self.Open();
		reader.Reference();
		IsEnabled = reader.Bool();
		byte shadows = reader.Byte();
		CastsShadows = shadows != 0;
		ShadowsOnly = shadows == 3;
		reader.Skip( 10 + 8 + 4 + 32 ); // flags, layer, lightmap index and placement
		Materials = reader.Array( reader.Reference );
		FirstSubMesh = reader.UInt16();
		SubMeshCount = reader.UInt16();
		BatchRoot = reader.Reference();
		if ( self.Class != ClassId.SkinnedMeshRenderer ) return;

		reader.Skip( 24 + 8 + 8 ); // probe overrides, sorting, quality, flags
		SkinnedMesh = reader.Reference();
		Bones = reader.Array( reader.Reference );
		BlendWeights = reader.Array( reader.Single );
	}
}

internal sealed class LodGroupData
{
	public Vector3 Center { get; }
	public float Size { get; }
	public (float Height, ObjectRef[] Renderers)[] Lods { get; }
	public bool IsEnabled { get; }

	public LodGroupData( ObjectRef self )
	{
		var reader = self.Open();
		reader.Reference();
		Center = reader.Vector3();
		Size = reader.Single();
		reader.Skip( 8 ); // fading
		Lods = reader.Array( () =>
		{
			float height = reader.Single();
			reader.Skip( 4 ); // fade width
			return (height, reader.Array( reader.Reference ));
		} );
		IsEnabled = reader.Bool();
	}
}

/// <summary>A collision shape in Unity's space. Only the fields of its own type are set.</summary>
internal sealed class ColliderData
{
	public ClassId Type { get; }
	public string Surface { get; }
	public bool IsSolid { get; }
	public Vector3 Center { get; }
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
		reader.Reference();
		var material = reader.Reference();
		Surface = material.IsNull ? null : material.Name;
		bool trigger = reader.Bool();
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

internal readonly record struct RigidbodyData( float Mass, float Drag, float AngularDrag, bool UseGravity, bool IsKinematic )
{
	public static RigidbodyData Read( ObjectRef self )
	{
		var reader = self.Open();
		reader.Reference();
		return new( reader.Single(), reader.Single(), reader.Single(), reader.Bool(), reader.Bool() );
	}
}

/// <summary>
/// What a physics object hangs from: another one, or the world if there is none. It turns around <paramref name="Axis"/> between
/// the two angles of <paramref name="Twist"/>, and tilts that axis by <paramref name="Swing"/>. Those are null where it's free.
/// </summary>
internal readonly record struct JointData( ObjectRef Body, Vector3 Anchor, Vector3 Axis, Vector2? Twist, float? Swing )
{
	const int Limited = 1, Free = 2;

	public static JointData Read( ObjectRef self )
	{
		var reader = self.Open();
		reader.Reference();
		var body = reader.Reference();
		reader.Reference(); // articulation body
		Vector3 anchor = reader.Vector3(), axis = reader.Vector3();
		reader.Skip( 4 + 12 + 12 ); // connected anchor, secondary axis
		reader.Skip( 12 ); // how it moves, which no joint in use lets it do
		int twists = reader.Int32(), swingsY = reader.Int32(), swingsZ = reader.Int32();
		float Limit( int motion )
		{
			float limit = reader.Single();
			reader.Skip( 8 ); // bounce, contact distance
			return motion == Limited ? limit : 0;
		}
		reader.Skip( 8 + 12 + 8 ); // linear limits, twist spring
		var twist = new Vector2( Limit( twists ), Limit( twists ) );
		reader.Skip( 8 ); // swing spring
		float swing = Math.Max( Limit( swingsY ), Limit( swingsZ ) );
		return new( body, anchor, axis, twists == Free ? null : twist, swingsY == Free || swingsZ == Free ? null : swing );
	}
}

/// <summary>A component with one of the game's own scripts. Its fields come last.</summary>
internal readonly record struct ScriptData( string Name, ObjectReader Fields )
{
	public static ScriptData Read( ObjectRef self )
	{
		var reader = self.Open();
		reader.Skip( 12 + 4 ); // object, enabled
		var script = reader.Reference();
		reader.String(); // name
		return new( script.IsNull ? "" : script.Name, reader );
	}
}

internal readonly record struct LightData( bool IsEnabled, int Type, Color Color, float Intensity, float Range, float SpotAngle, float InnerSpotAngle, bool HasShadows, bool IsBaked )
{
	public const int Spot = 0, Directional = 1, Point = 2;
	const int Baked = 2;

	public static LightData Read( ObjectRef self )
	{
		var reader = self.Open();
		reader.Reference();
		bool enabled = reader.Bool();
		reader.Align();
		int type = reader.Int32();
		reader.Skip( 4 ); // shape
		var light = new LightData( enabled, type, reader.Color(), reader.Single(), reader.Single(), reader.Single(), reader.Single(), false, false );
		reader.Skip( 4 ); // cookie size
		bool shadows = reader.Int32() != 0;
		reader.Skip( 24 + 64 + 4 ); // shadow settings
		reader.Reference(); // cookie
		reader.Skip( 4 + 20 ); // halo, baking
		reader.Reference(); // flare
		reader.Skip( 12 ); // mode, masks
		return light with { HasShadows = shadows, IsBaked = reader.Int32() == Baked };
	}
}

internal readonly record struct AudioSourceData( bool IsEnabled, ObjectRef Clip, bool PlayOnAwake, float Volume, float Pitch, bool Loop, bool Mute, float MinDistance, float MaxDistance )
{
	public static AudioSourceData Read( ObjectRef self )
	{
		var reader = self.Open();
		reader.Reference();
		bool enabled = reader.Bool();
		reader.Align();
		reader.Reference(); // mixer group
		var clip = reader.Reference();
		bool playOnAwake = reader.Bool();
		reader.Align();
		float volume = reader.Single(), pitch = reader.Single();
		bool loop = reader.Bool(), mute = reader.Bool();
		reader.Align();
		reader.Skip( 8 ); // priority, doppler
		return new( enabled, clip, playOnAwake, volume, pitch, loop, mute, reader.Single(), reader.Single() );
	}
}

internal readonly record struct ReflectionProbeData( bool IsEnabled, Vector3 Size, Vector3 Center, float Intensity, float BlendDistance, bool HasParallax, int Importance, ObjectRef Texture )
{
	public static ReflectionProbeData Read( ObjectRef self )
	{
		var reader = self.Open();
		reader.Reference();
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
}

internal sealed class RenderSettingsData
{
	public bool HasFog { get; }
	public Color FogColor { get; }
	public bool IsLinearFog { get; }
	public float FogStart { get; }
	public float FogEnd { get; }
	public Color AmbientSky { get; }
	public Color AmbientEquator { get; }
	public Color AmbientGround { get; }
	public ObjectRef Skybox { get; }
	public float ReflectionIntensity { get; }
	public ObjectRef SkyReflection { get; }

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
		AmbientSky = reader.Color();
		AmbientEquator = reader.Color();
		AmbientGround = reader.Color();
		reader.Skip( 8 + 16 ); // ambient intensity and mode, shadow colour
		Skybox = reader.Reference();
		reader.Skip( 12 ); // halo and flare strength
		reader.Reference();
		reader.Reference();
		reader.Skip( 12 ); // reflection mode, resolution, bounces
		ReflectionIntensity = reader.Single();
		var custom = reader.Reference();
		// Nine harmonics for each colour. The first is constant, the second is along Y.
		var probe = new float[27];
		for ( int i = 0; i < probe.Length; i++ ) probe[i] = reader.Single();
		Ambient = new( probe[0] - probe[6], probe[9] - probe[15], probe[18] - probe[24] );
		AmbientUp = new( probe[1], probe[10], probe[19] );
		var generated = reader.Reference();
		SkyReflection = custom.IsNull ? generated : custom;
	}
}

internal readonly record struct AnimatorData( ObjectRef Avatar, ObjectRef Controller )
{
	public static AnimatorData Read( ObjectRef self )
	{
		var reader = self.Open();
		reader.Reference();
		reader.Skip( 4 ); // enabled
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
		reader.String();
		reader.Skip( 4 );
		reader.Array<int>( () =>
		{
			reader.Skip( 8 + 12 ); // state machine, body mask
			reader.Skip( reader.Count( 8 ) * 8 ); // skeleton mask
			reader.Skip( 12 + 2 ); // binding, blending, weight, flags
			reader.Align();
			return 0;
		} );

		var defaults = reader.Array( () =>
		{
			var states = reader.Array( () => State( reader ) );
			reader.Array( () => Transition( reader ) );
			reader.Array<int>( () => // selectors
			{
				reader.Array<int>( () =>
				{
					reader.Skip( 4 );
					reader.Skip( reader.Count( 16 ) * 16 );
					return 0;
				} );
				reader.Skip( 4 + 1 );
				reader.Align();
				return 0;
			} );
			uint start = reader.UInt32();
			reader.Skip( 4 );
			return start < states.Length ? states[start] : -1;
		} );

		reader.Skip( reader.Count( 12 ) * 12 ); // parameters and their defaults
		reader.Skip( reader.Count( 12 ) * 12 );
		reader.Skip( reader.Count( 16 ) * 16 );
		reader.Skip( reader.Count( 12 ) * 12 );
		reader.Skip( reader.Count( 4 ) * 4 );
		reader.Skip( reader.Count( 4 ) * 4 );
		reader.Skip( reader.Count() );
		reader.Align();
		for ( int i = reader.Count(); i > 0; i-- )
		{
			reader.Skip( 4 );
			reader.String();
		}

		Clips = reader.Array( reader.Reference );
		if ( defaults.Length > 0 && (uint)defaults[0] < Clips.Length ) DefaultClip = Clips[defaults[0]];
	}

	/// <summary>Returns the index of the first clip that the state plays, or -1.</summary>
	static int State( ObjectReader reader )
	{
		reader.Array( () => Transition( reader ) );
		reader.Skip( reader.Count( 4 ) * 4 );
		var trees = reader.Array( () => reader.Array( () =>
		{
			reader.Skip( 12 ); // blend type and parameters
			reader.Skip( reader.Count( 4 ) * 4 ); // children
			reader.Skip( reader.Count( 4 ) * 4 ); // thresholds
			reader.Skip( reader.Count( 8 ) * 8 ); // positions, magnitudes, and the vectors between them
			reader.Skip( reader.Count( 4 ) * 4 );
			reader.Skip( reader.Count( 8 ) * 8 );
			reader.Skip( reader.Count( 4 ) * 4 );
			reader.Array<int>( () =>
			{
				reader.Skip( reader.Count( 4 ) * 4 );
				return 0;
			} );
			reader.Skip( reader.Count( 4 ) * 4 ); // direct blending
			reader.Bool();
			reader.Align();
			int clip = reader.Int32();
			reader.Skip( 8 + 1 ); // duration, offset, mirroring
			reader.Align();
			return clip;
		} ) );
		reader.Skip( 8 * 4 + 8 + 4 ); // names, parameters, speed, flags
		return trees.SelectMany( t => t ).FirstOrDefault( c => c >= 0, -1 );
	}

	static int Transition( ObjectReader reader )
	{
		reader.Skip( reader.Count( 16 ) * 16 ); // conditions
		reader.Skip( 16 + 12 + 2 );
		reader.Align();
		reader.Skip( 4 + 2 );
		reader.Align();
		return 0;
	}
}
