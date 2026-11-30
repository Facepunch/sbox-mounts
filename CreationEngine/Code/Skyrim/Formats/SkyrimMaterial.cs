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
		OwnEmit = 1u << 22,
		Decal = 1u << 26,
		DynamicDecal = 1u << 27,
	}

	[Flags]
	public enum Flags2 : uint
	{
		DoubleSided = 1u << 4,
		VertexColors = 1u << 5,
		GlowMap = 1u << 6,
		BackLighting = 1u << 27,
		TreeAnimation = 1u << 29,
	}

	const uint EnvironmentMapType = 1, FaceType = 4, SkinTintType = 5, HairTintType = 6;

	/// <summary>The texture clamp mode of surfaces whose textures don't repeat along either axis.</summary>
	const uint ClampBoth = 0;

	public Flags1 ShaderFlags1 { get; init; }
	public Flags2 ShaderFlags2 { get; init; }

	public string Color { get; init; }
	public string Normal { get; init; }
	public string Glow { get; init; }
	public string Environment { get; init; }
	public string EnvironmentMask { get; init; }
	public string Greyscale { get; init; }

	public Color EmissiveColor { get; init; }
	public float EmissiveMultiple { get; init; }
	public float Glossiness { get; init; } = 80;
	public Color SpecularColor { get; init; } = global::Color.White;
	public float SpecularStrength { get; init; } = 1;
	public float EnvironmentScale { get; init; }
	public float RefractionStrength { get; init; }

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
	/// <summary>Water, whose looks are up to the form that it's placed with.</summary>
	public bool IsWater { get; init; }

	public override IEnumerable<string> Textures => [Color, Normal, Glow, Environment, EnvironmentMask, Greyscale, FaceTint];

	public override bool IsSolid => base.IsSolid && !Refracts && !IsWater;
	public override bool DoubleSided => (ShaderFlags2 & Flags2.DoubleSided) != 0;
	public override bool IsDecal => (ShaderFlags1 & (Flags1.Decal | Flags1.DynamicDecal)) != 0;
	public override bool HasVertexColors => (ShaderFlags2 & Flags2.VertexColors) != 0;

	/// <summary>That of trees is how much the wind moves them instead.</summary>
	public override bool HasVertexAlpha => (ShaderFlags1 & Flags1.VertexAlpha) != 0 && (ShaderFlags2 & Flags2.TreeAnimation) == 0;

	/// <summary>
	/// Null if the property isn't one that can be drawn as a static surface, such as the sky.
	/// </summary>
	public static SurfaceMaterial Read( NifFile file, NifShape shape )
	{
		int controller = -1;
		var material = file.TypeOf( shape.ShaderProperty ) switch
		{
			"BSLightingShaderProperty" => ReadLighting( file, shape.ShaderProperty, out controller ),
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
		NifChannel.EnvironmentScale => (ShaderFlags1 & Flags1.EnvironmentMapping) != 0,
		NifChannel.RefractionStrength => Refracts,
		_ => base.Uses( channel )
	};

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
			EmissiveColor = reader.Color3(),
			EmissiveMultiple = reader.Single(),
		};
		bool clamps = reader.UInt32() == ClampBoth;
		float alpha = reader.Single();
		float refraction = reader.Single();
		float glossiness = reader.Single();
		var specularColor = reader.Color3();
		float specular = reader.Single();
		reader.Skip( 8 ); // soft and rim lighting

		return material with
		{
			Alpha = alpha,
			ClampsTexCoords = clamps,
			RefractionStrength = refraction,
			Glossiness = glossiness,
			SpecularColor = specularColor,
			SpecularStrength = specular,
			FaceTint = type == FaceType ? TextureAt( 6 ) : null,
			Tint = type switch
			{
				FaceType when TextureAt( 6 ) is not null => SkyrimTint.Face,
				SkinTintType => SkyrimTint.Skin,
				HairTintType => SkyrimTint.Hair,
				_ => SkyrimTint.None,
			},
			TintColor = type is SkinTintType or HairTintType ? reader.Color3() : default,
			EnvironmentScale = type == EnvironmentMapType && material.Environment is not null ? reader.Single() : 0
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
		reader.UInt32(); // clamp mode and lighting influence

		float start = reader.Single(), stop = reader.Single(), startOpacity = reader.Single(), stopOpacity = reader.Single();
		var emissive = reader.Color4();
		float multiple = reader.Single();
		reader.Single(); // soft falloff depth
		return material with
		{
			Falloff = new( start, stop, startOpacity, stopOpacity ),
			EmissiveColor = emissive,
			EmissiveMultiple = multiple,
			Alpha = emissive.a,
			Greyscale = reader.SizedString()
		};
	}
}
