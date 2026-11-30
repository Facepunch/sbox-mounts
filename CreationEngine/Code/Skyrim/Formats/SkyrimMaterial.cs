namespace CreationEngine.Formats;

/// <summary>
/// How a surface's color is changed to suit whoever it's part of.
/// </summary>
public enum SkyrimTint
{
	None = 0,
	Face = 1,
	Skin = 2,
	Hair = 3,
}

/// <summary>
/// A surface as Skyrim has them, in the shader and alpha properties of a shape.
/// </summary>
public sealed record SkyrimMaterial : SurfaceMaterial
{
	[Flags]
	public enum Flags1 : uint
	{
		Specular = 1u << 0,
		VertexAlpha = 1u << 3,
		GreyscaleToColor = 1u << 4,
		GreyscaleToAlpha = 1u << 5,
		UseFalloff = 1u << 6,
		EnvironmentMapping = 1u << 7,
		ModelSpaceNormals = 1u << 12,
		Refraction = 1u << 15,
		FireRefraction = 1u << 16,
		OwnEmit = 1u << 22,
		Decal = 1u << 26,
		DynamicDecal = 1u << 27,
		SoftEffect = 1u << 30,
	}

	[Flags]
	public enum Flags2 : uint
	{
		DoubleSided = 1u << 4,
		VertexColors = 1u << 5,
		GlowMap = 1u << 6,
		AnisotropicLighting = 1u << 21,
		SoftLighting = 1u << 25,
		RimLighting = 1u << 26,
		BackLighting = 1u << 27,
		TreeAnimation = 1u << 29,
		EffectLighting = 1u << 30,
	}

	const uint EnvironmentMapType = 1, FaceType = 4, SkinTintType = 5, HairTintType = 6, MultilayerType = 11, SparkleType = 14, EyeType = 16;

	/// <summary>The texture clamp mode of surfaces whose textures don't repeat along either axis.</summary>
	const uint ClampBoth = 0;

	public Flags1 ShaderFlags1 { get; init; }
	public Flags2 ShaderFlags2 { get; init; }

	public string Color { get; init; }
	public string Normal { get; init; }

	/// <summary>What of it glows, or else the light that gets through it.</summary>
	public string Glow { get; init; }

	/// <summary>What the color of a face is multiplied by.</summary>
	public string Detail { get; init; }

	public string Environment { get; init; }
	public string EnvironmentMask { get; init; }

	/// <summary>What's underneath the surface.</summary>
	public string Inner { get; init; }

	/// <summary>The highlights of what has model space normals, or else the light that gets through from behind.</summary>
	public string Specular { get; init; }

	public string Greyscale { get; init; }

	public Color EmissiveColor { get; init; }
	public float EmissiveMultiple { get; init; }
	public float Glossiness { get; init; } = 80;
	public Color SpecularColor { get; init; } = global::Color.White;
	public float SpecularStrength { get; init; } = 1;
	public float EnvironmentScale { get; init; }
	public float RefractionStrength { get; init; }

	/// <summary>How far light wraps around it.</summary>
	public float Softness { get; init; }

	/// <summary>How narrow the light around its edges is.</summary>
	public float RimPower { get; init; }

	/// <summary>How far down what's underneath is, how much the surface bends the view of it, and the scale of its texture.</summary>
	public Vector4 InnerLayer { get; init; }

	/// <summary>The scale, sharpness, amount and spread of its sparkles, which only covers have any use for.</summary>
	public Vector4 Sparkles { get; init; }

	/// <summary>Whether it's an eye, whose shape has the normals that it reflects by.</summary>
	public bool IsEye { get; init; }

	/// <summary>What's on top of it, going by the form it's placed as, or null.</summary>
	public SkyrimProjection Projection { get; init; }

	/// <summary>How far in front of something an effect starts to fade, in the game's units.</summary>
	public float FadeDepth { get; init; }

	/// <summary>How much of an effect's color is lit.</summary>
	public float LightingInfluence { get; init; }

	public SkyrimTint Tint { get; init; }
	public Color TintColor { get; init; }

	/// <summary>The tint of each part of a face.</summary>
	public string FaceTint { get; init; }

	/// <summary>Start and stop angle cosines, then the opacity at each.</summary>
	public Vector4 Falloff { get; init; }

	/// <summary>Only seen by how it distorts what's behind it.</summary>
	public bool Refracts => !IsEffect && (ShaderFlags1 & Flags1.Refraction) != 0;

	public override bool IsInvisible => Refracts && RefractionStrength <= 0 && !IsAnimated( NifChannel.RefractionStrength );

	public bool Emits => (ShaderFlags1 & Flags1.OwnEmit) != 0 || (ShaderFlags2 & Flags2.GlowMap) != 0;

	/// <summary>Whether it's of a kind that reflects a cubemap, if there's any and it's not left at nothing.</summary>
	public bool Reflects => (ShaderFlags1 & Flags1.EnvironmentMapping) != 0 || IsEye || Inner is not null;

	public override IEnumerable<string> Textures =>
		[Color, Normal, Glow, Detail, Environment, EnvironmentMask, Inner, Specular, Greyscale, FaceTint, .. Projection?.Textures ?? []];

	public override bool IsSolid => base.IsSolid && !Refracts && !IsWater;
	public override bool DoubleSided => (ShaderFlags2 & Flags2.DoubleSided) != 0;
	public override bool IsDecal => (ShaderFlags1 & (Flags1.Decal | Flags1.DynamicDecal)) != 0;
	public override bool HasVertexColors => (ShaderFlags2 & Flags2.VertexColors) != 0;

	/// <summary>Whether the wind moves it.</summary>
	public bool IsTree => (ShaderFlags2 & Flags2.TreeAnimation) != 0;

	/// <summary>That of trees is how much the wind moves them instead.</summary>
	public override bool HasVertexAlpha => (ShaderFlags1 & Flags1.VertexAlpha) != 0 && !IsTree;

	/// <summary>
	/// Null if the property isn't one that can be drawn as a static surface, such as the sky.
	/// </summary>
	public static SurfaceMaterial Read( NifFile file, NifShape shape )
	{
		int controller = -1;
		var material = file.TypeOf( shape.ShaderProperty ) switch
		{
			"BSLightingShaderProperty" => ReadLighting( file, shape.ShaderProperty, out controller ) with { IsEye = shape.ReflectionNormals is not null },
			"BSEffectShaderProperty" => ReadEffect( file, shape.ShaderProperty, out controller ),
			"BSWaterShaderProperty" => new SkyrimMaterial { IsWater = true },
			_ => null
		};
		return material?.WithProperties( file, shape, controller );
	}

	protected override SurfaceMaterial WithValue( NifChannel channel, Vector3 value ) => channel switch
	{
		NifChannel.EmissiveColor => this with { EmissiveColor = new( value.x, value.y, value.z, EmissiveColor.a ) },
		NifChannel.EmissiveMultiple => this with { EmissiveMultiple = value.x },
		NifChannel.FalloffStart => this with { Falloff = new( value.x, Falloff.y, Falloff.z, Falloff.w ) },
		NifChannel.FalloffStop => this with { Falloff = new( Falloff.x, value.x, Falloff.z, Falloff.w ) },
		NifChannel.FalloffStartOpacity => this with { Falloff = new( Falloff.x, Falloff.y, value.x, Falloff.w ) },
		NifChannel.FalloffStopOpacity => this with { Falloff = new( Falloff.x, Falloff.y, Falloff.z, value.x ) },
		NifChannel.Glossiness => this with { Glossiness = value.x },
		NifChannel.SpecularStrength => this with { SpecularStrength = value.x },
		NifChannel.SpecularColor => this with { SpecularColor = new( value.x, value.y, value.z ) },
		NifChannel.EnvironmentScale => this with { EnvironmentScale = value.x },
		NifChannel.RefractionStrength => this with { RefractionStrength = value.x },
		_ => base.WithValue( channel, value )
	};

	protected override bool Uses( NifChannel channel ) => channel switch
	{
		NifChannel.EmissiveColor or NifChannel.EmissiveMultiple => IsEffect || Emits && Blend != NifBlend.Multiply,
		NifChannel.FalloffStart or NifChannel.FalloffStop or NifChannel.FalloffStartOpacity or NifChannel.FalloffStopOpacity => (ShaderFlags1 & Flags1.UseFalloff) != 0,
		NifChannel.Glossiness or NifChannel.SpecularStrength or NifChannel.SpecularColor => (ShaderFlags1 & Flags1.Specular) != 0,
		NifChannel.EnvironmentScale => Reflects,
		NifChannel.RefractionStrength => Refracts,
		_ => base.Uses( channel )
	};

	/// <summary>Whether a shader property's normals aren't in the space of each vertex.</summary>
	public static bool HasModelSpaceNormals( NifFile file, int index )
	{
		if ( file.TypeOf( index ) != "BSLightingShaderProperty" )
			return false;
		var reader = file.Open( index );
		reader.UInt32(); // type
		ReadObject( ref reader );
		return ((Flags1)reader.UInt32() & Flags1.ModelSpaceNormals) != 0;
	}

	/// <summary>The centers of the left and right eyes in the space of a shape, or null if it's something else.</summary>
	public static (Vector3 Left, Vector3 Right)? ReadEyes( NifFile file, int index )
	{
		if ( file.TypeOf( index ) != "BSLightingShaderProperty" || file.Open( index ).UInt32() != EyeType )
			return null;

		const int commonSize = 84, environmentScaleSize = 4;
		var reader = file.Open( index );
		reader.UInt32(); // type
		ReadObject( ref reader );
		reader.Skip( commonSize + environmentScaleSize );
		return (reader.Vector3(), reader.Vector3());
	}

	static SkyrimMaterial ReadLighting( NifFile file, int index, out int controller )
	{
		var reader = file.Open( index );
		uint type = reader.UInt32();
		controller = ReadObject( ref reader );

		var material = new SkyrimMaterial
		{
			ShaderFlags1 = (Flags1)reader.UInt32(),
			ShaderFlags2 = (Flags2)reader.UInt32(),
			UvOffset = reader.Vector2(),
			UvScale = reader.Vector2(),
		};
		var textures = ReadTextures( file, reader.Int32() );
		string TextureAt( int i ) => i < textures.Length && textures[i].Length > 0 ? textures[i] : null;

		material = material with
		{
			Color = TextureAt( 0 ),
			Normal = TextureAt( 1 ),
			Glow = TextureAt( 2 ),
			Environment = TextureAt( 4 ),
			EnvironmentMask = TextureAt( 5 ),
			Specular = TextureAt( 7 ),
			EmissiveColor = reader.Color3(),
			EmissiveMultiple = reader.Single(),
		};
		bool clamps = reader.UInt32() == ClampBoth;
		float alpha = reader.Single();
		float refraction = reader.Single();
		float glossiness = reader.Single();
		var specularColor = reader.Color3();
		float specular = reader.Single();
		float softness = reader.Single();
		float rimPower = reader.Single();

		// What depends on the type.
		var tint = type is SkinTintType or HairTintType ? reader.Color3() : default;
		var innerLayer = type == MultilayerType ? new Vector4( reader.Single(), reader.Single(), reader.Single(), reader.Single() ) : default;
		var sparkles = type == SparkleType ? new Vector4( reader.Single(), reader.Single(), reader.Single(), reader.Single() ) : default;
		float environment = type is EnvironmentMapType or MultilayerType or EyeType ? reader.Single() : 0;

		return material with
		{
			Alpha = alpha,
			ClampsTexCoords = clamps,
			RefractionStrength = refraction,
			Glossiness = glossiness,
			SpecularColor = specularColor,
			SpecularStrength = specular,
			Softness = softness,
			RimPower = rimPower,
			Detail = type == FaceType ? TextureAt( 3 ) : null,
			Inner = type == MultilayerType ? TextureAt( 6 ) : null,
			InnerLayer = innerLayer,
			Sparkles = sparkles,
			FaceTint = type == FaceType ? TextureAt( 6 ) : null,
			Tint = type switch
			{
				FaceType when TextureAt( 6 ) is not null => SkyrimTint.Face,
				SkinTintType => SkyrimTint.Skin,
				HairTintType => SkyrimTint.Hair,
				_ => SkyrimTint.None,
			},
			TintColor = tint,
			EnvironmentScale = material.Environment is not null ? environment : 0
		};
	}

	static string[] ReadTextures( NifFile file, int index )
	{
		if ( file.TypeOf( index ) != "BSShaderTextureSet" )
			return [];

		var reader = file.Open( index );
		var textures = new string[reader.Count( 4 )];
		for ( int i = 0; i < textures.Length; i++ )
			textures[i] = reader.SizedString();
		return textures;
	}

	static SkyrimMaterial ReadEffect( NifFile file, int index, out int controller )
	{
		var reader = file.Open( index );
		controller = ReadObject( ref reader );

		var material = new SkyrimMaterial
		{
			IsEffect = true,
			ShaderFlags1 = (Flags1)reader.UInt32(),
			ShaderFlags2 = (Flags2)reader.UInt32(),
			UvOffset = reader.Vector2(),
			UvScale = reader.Vector2(),
			Color = reader.SizedString(),
		};
		uint options = reader.UInt32(); // clamp mode, then lighting influence

		float start = reader.Single(), stop = reader.Single(), startOpacity = reader.Single(), stopOpacity = reader.Single();
		var emissive = reader.Color4();
		float multiple = reader.Single();
		float fadeDepth = reader.Single();
		return material with
		{
			FadeDepth = (material.ShaderFlags1 & Flags1.SoftEffect) != 0 ? fadeDepth : 0,
			LightingInfluence = (material.ShaderFlags2 & Flags2.EffectLighting) != 0 ? (options >> 8 & 255) / 255f : 0,
			Falloff = new( start, stop, startOpacity, stopOpacity ),
			EmissiveColor = emissive,
			EmissiveMultiple = multiple,
			Alpha = emissive.a,
			Greyscale = reader.SizedString()
		};
	}
}
