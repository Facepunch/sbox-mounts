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
	public float RefractionStrength { get; init; }

	public NifTint Tint { get; init; }
	public Color TintColor { get; init; }

	/// <summary>The tint of each part of a face.</summary>
	public string FaceTint { get; init; }

	/// <summary>Start and stop angle cosines, then the opacity at each.</summary>
	public Vector4 Falloff { get; init; }

	public NifBlend Blend { get; init; }
	public bool AlphaTest { get; init; }
	public float AlphaThreshold { get; init; }

	/// <summary>What keeps changing, in place of the values above.</summary>
	public IReadOnlyList<NifTrack> Tracks { get; init; } = [];

	/// <summary>Whether the texture coordinates are left for the shader to transform.</summary>
	public bool MovesTexCoords => Tracks.Any( x => x.Channel is NifChannel.OffsetU or NifChannel.OffsetV or NifChannel.ScaleU or NifChannel.ScaleV );

	/// <summary>Only seen by how it distorts what's behind it.</summary>
	public bool Refracts => !IsEffect && (ShaderFlags1 & Flags1.Refraction) != 0;

	/// <summary>Whether there's nothing to see at any time.</summary>
	public bool IsInvisible => Refracts && RefractionStrength <= 0 && !Tracks.Any( x => x.Channel == NifChannel.RefractionStrength );

	public bool Emits => (ShaderFlags1 & Flags1.OwnEmit) != 0 || (ShaderFlags2 & Flags2.GlowMap) != 0;
	public bool DoubleSided => (ShaderFlags2 & Flags2.DoubleSided) != 0;
	public bool IsDecal => (ShaderFlags1 & (Flags1.Decal | Flags1.DynamicDecal)) != 0;

	/// <summary>
	/// Null if the property isn't one that can be drawn as a static surface, such as water.
	/// </summary>
	public static NifMaterial Read( NifFile file, NifShape shape )
	{
		int controller = -1, alphaController = -1;
		var material = file.TypeOf( shape.ShaderProperty ) switch
		{
			"BSLightingShaderProperty" => ReadLighting( file, shape.ShaderProperty, out controller ),
			"BSEffectShaderProperty" => ReadEffect( file, shape.ShaderProperty, out controller ),
			_ => null
		};
		if ( material is null )
			return null;

		if ( file.TypeOf( shape.AlphaProperty ) == "NiAlphaProperty" )
		{
			var reader = file.Open( shape.AlphaProperty );
			alphaController = ReadObject( ref reader );
			int flags = reader.UInt16();
			int threshold = reader.Byte();
			material = material with
			{
				Blend = (flags & 1) != 0 ? BlendFor( flags >> 1 & 15, flags >> 5 & 15 ) : NifBlend.Opaque,
				AlphaTest = (flags & 1 << 9) != 0 && (flags >> 10 & 7) is 4 or 6, // greater, or greater or equal
				AlphaThreshold = threshold / 255f
			};
		}

		if ( !file.IsBlock( controller ) && !file.IsBlock( alphaController ) )
			return material;

		var animation = new NifAnimation( file );
		animation.Add( shape.ShaderProperty, controller );
		animation.Add( shape.AlphaProperty, alphaController );
		return material.Animate( animation.Tracks.Values );
	}

	NifMaterial Animate( IReadOnlyCollection<NifTrack> tracks )
	{
		var material = this;
		foreach ( var track in tracks.Where( x => x.Samples.Length == 1 ) )
			material = material.WithValue( track.Channel, track.Samples[0] );

		var moving = tracks.Where( x => x.Samples.Length > 1 && material.Uses( x.Channel ) ).ToArray();
		return moving.Length > 0 ? material with { Tracks = moving } : material;
	}

	NifMaterial WithValue( NifChannel channel, Vector3 value ) => channel switch
	{
		NifChannel.OffsetU => this with { UvOffset = new( value.x, UvOffset.y ) },
		NifChannel.OffsetV => this with { UvOffset = new( UvOffset.x, value.x ) },
		NifChannel.ScaleU => this with { UvScale = new( value.x, UvScale.y ) },
		NifChannel.ScaleV => this with { UvScale = new( UvScale.x, value.x ) },
		NifChannel.Alpha => this with { Alpha = value.x },
		NifChannel.AlphaThreshold => this with { AlphaThreshold = value.x },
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
		_ => this
	};

	/// <summary>Whether a channel makes any difference to how this looks.</summary>
	bool Uses( NifChannel channel ) => channel switch
	{
		NifChannel.AlphaThreshold => AlphaTest,
		NifChannel.EmissiveColor or NifChannel.EmissiveMultiple => IsEffect || Emits && Blend != NifBlend.Multiply,
		NifChannel.FalloffStart or NifChannel.FalloffStop or NifChannel.FalloffStartOpacity or NifChannel.FalloffStopOpacity => (ShaderFlags1 & Flags1.UseFalloff) != 0,
		NifChannel.Glossiness or NifChannel.SpecularStrength or NifChannel.SpecularColor => (ShaderFlags1 & Flags1.Specular) != 0,
		NifChannel.EnvironmentScale => (ShaderFlags1 & Flags1.EnvironmentMapping) != 0,
		NifChannel.RefractionStrength => Refracts,
		_ => true
	};

	static NifBlend BlendFor( int source, int destination )
	{
		const int one = 0, zero = 1, sourceColor = 2, destinationColor = 4;
		if ( destination == one ) return NifBlend.Additive;
		if ( destination == sourceColor || source == destinationColor && destination == zero ) return NifBlend.Multiply;
		return destination == zero ? NifBlend.Opaque : NifBlend.Translucent;
	}

	/// <summary>Gives back its controller.</summary>
	static int ReadObject( ref NifReader reader )
	{
		reader.Int32(); // name
		reader.Refs(); // extra data
		return reader.Int32();
	}

	static NifMaterial ReadLighting( NifFile file, int index, out int controller )
	{
		var reader = file.Open( index );
		uint type = reader.UInt32();
		controller = ReadObject( ref reader );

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
		float refraction = reader.Single();
		float glossiness = reader.Single();
		var specularColor = reader.Color3();
		float specular = reader.Single();
		reader.Skip( 8 ); // soft and rim lighting

		return material with
		{
			Alpha = alpha,
			RefractionStrength = refraction,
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

	static NifMaterial ReadEffect( NifFile file, int index, out int controller )
	{
		var reader = file.Open( index );
		controller = ReadObject( ref reader );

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
