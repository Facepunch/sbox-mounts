namespace CreationEngine.Formats;

public enum NifBlend { Opaque, Translucent, Additive, Multiply }

/// <summary>
/// How a surface's color is changed to suit whoever it's part of.
/// </summary>
public enum NifTint
{
	None = 0,
	Face = 1,
	Skin = 2,
	Hair = 3,
}

/// <summary>
/// The shader and alpha properties of a shape.
/// </summary>
public sealed record NifMaterial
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
	}

	const uint EnvironmentMapType = 1, FaceType = 4, SkinTintType = 5, HairTintType = 6;

	/// <summary>An unlit effect, rather than a lit surface.</summary>
	public bool IsEffect { get; init; }

	public Flags1 ShaderFlags1 { get; init; }
	public Flags2 ShaderFlags2 { get; init; }
	public Vector2 UvOffset { get; init; }
	public Vector2 UvScale { get; init; } = new( 1, 1 );

	public string Color { get; init; }
	public string Normal { get; init; }
	public string Glow { get; init; }
	public string Environment { get; init; }
	public string EnvironmentMask { get; init; }
	public string Greyscale { get; init; }

	public Color EmissiveColor { get; init; }
	public float EmissiveMultiple { get; init; }
	public float Alpha { get; init; } = 1;
	public float Glossiness { get; init; } = 80;
	public Color SpecularColor { get; init; } = global::Color.White;
	public float SpecularStrength { get; init; } = 1;
	public float EnvironmentScale { get; init; }

	public NifTint Tint { get; init; }
	public Color TintColor { get; init; }

	/// <summary>The tint of each part of a face.</summary>
	public string FaceTint { get; init; }

	/// <summary>Start and stop angle cosines, then the opacity at each.</summary>
	public Vector4 Falloff { get; init; }

	public NifBlend Blend { get; init; }
	public bool AlphaTest { get; init; }
	public float AlphaThreshold { get; init; }

	public bool DoubleSided => (ShaderFlags2 & Flags2.DoubleSided) != 0;
	public bool IsDecal => (ShaderFlags1 & (Flags1.Decal | Flags1.DynamicDecal)) != 0;

	/// <summary>
	/// Null if the property isn't one that can be drawn as a static surface, such as water.
	/// </summary>
	public static NifMaterial Read( NifFile file, NifShape shape )
	{
		var material = file.TypeOf( shape.ShaderProperty ) switch
		{
			"BSLightingShaderProperty" => ReadLighting( file, shape.ShaderProperty ),
			"BSEffectShaderProperty" => ReadEffect( file, shape.ShaderProperty ),
			_ => null
		};
		if ( material is null || file.TypeOf( shape.AlphaProperty ) != "NiAlphaProperty" )
			return material;

		var reader = file.Open( shape.AlphaProperty );
		SkipObject( ref reader );
		int flags = reader.UInt16();
		int threshold = reader.Byte();
		return material with
		{
			Blend = (flags & 1) != 0 ? BlendFor( flags >> 1 & 15, flags >> 5 & 15 ) : NifBlend.Opaque,
			AlphaTest = (flags & 1 << 9) != 0 && (flags >> 10 & 7) is 4 or 6, // greater, or greater or equal
			AlphaThreshold = threshold / 255f
		};
	}

	static NifBlend BlendFor( int source, int destination )
	{
		const int one = 0, zero = 1, sourceColor = 2, destinationColor = 4;
		if ( destination == one ) return NifBlend.Additive;
		if ( destination == sourceColor || source == destinationColor && destination == zero ) return NifBlend.Multiply;
		return destination == zero ? NifBlend.Opaque : NifBlend.Translucent;
	}

	static void SkipObject( ref NifReader reader )
	{
		reader.Int32(); // name
		reader.Refs(); // extra data
		reader.Int32(); // controller
	}

	static NifMaterial ReadLighting( NifFile file, int index )
	{
		var reader = file.Open( index );
		uint type = reader.UInt32();
		SkipObject( ref reader );

		var material = new NifMaterial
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
		reader.UInt32(); // texture clamp mode
		float alpha = reader.Single();
		reader.Single(); // refraction strength
		float glossiness = reader.Single();
		var specularColor = reader.Color3();
		float specular = reader.Single();
		reader.Skip( 8 ); // soft and rim lighting

		return material with
		{
			Alpha = alpha,
			Glossiness = glossiness,
			SpecularColor = specularColor,
			SpecularStrength = specular,
			FaceTint = type == FaceType ? TextureAt( 6 ) : null,
			Tint = type switch
			{
				FaceType when TextureAt( 6 ) is not null => NifTint.Face,
				SkinTintType => NifTint.Skin,
				HairTintType => NifTint.Hair,
				_ => NifTint.None,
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

	static NifMaterial ReadEffect( NifFile file, int index )
	{
		var reader = file.Open( index );
		SkipObject( ref reader );

		var material = new NifMaterial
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
