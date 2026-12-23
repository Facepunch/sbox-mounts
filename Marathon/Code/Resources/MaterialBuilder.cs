using Marathon.Formats;

namespace Marathon;

/// <summary>
/// Turns a game material into one for the mount's own shader (Assets/shaders/marathon.shader), which
/// reads the game's textures as they are stored.
///
/// The texture table says nothing about what each texture is for, but there are only a few layouts:
///   gear         0 colour (BC7), 1 normal, 3 packed surface map (metalness red, smoothness alpha).
///   environment  0 colour (BC1), then masks, a packed surface map (smoothness red, occlusion green,
///                blue empty) and one or more normal maps: tiling details first, the object's own last.
///   markings     0 a shared sheet of markings, laid over a plain colour by its alpha, and no surface maps.
/// Gear is read directly. Everything else is described by <see cref="MaterialBake"/>, which runs the
/// material's own shader; the other layouts are only for the few whose shader can't be run.
/// </summary>
internal static class MaterialBuilder
{
	internal const string Shader = "shaders/marathon.shader";

	/// <summary>Average colours decide what a texture is; they come from its smallest mips.</summary>
	readonly record struct Map( uint Tag, TigerTexture Info, Color Average )
	{
		public bool IsColor => Info.Format is 72 or 75 or 78 or 99;
		public bool IsNormal => !IsColor && Info.Format is 98 or 83 or 84 && MathF.Abs( Average.r - 0.5f ) < 0.06f && MathF.Abs( Average.g - 0.5f ) < 0.06f && Average.b > 0.6f;
		public bool IsEnvironmentSurface => Info.Format == 98 && Average.b < 0.02f && Average.a > 0.98f && Average.g > 0.3f;
		/// <summary>Grey with something else in its alpha: the shared wear and dirt masks.</summary>
		public bool IsMask => Average.a < 0.9f && MathF.Abs( Average.r - Average.g ) < 0.01f && MathF.Abs( Average.g - Average.b ) < 0.01f;
		public bool Fits( Map other ) => Info.Width * other.Info.Height == Info.Height * other.Info.Width;
	}

	/// <summary>Plain white, on every gun: the places for stickers, which the game fills or leaves out.</summary>
	const uint EmptySticker = 0x80AB6A6F;

	/// <returns>Null for a material that isn't to be drawn.</returns>
	public static Material Build( MarathonMount mount, uint hash, bool blended, int paint = 0 )
	{
		var material = Sandbox.Material.Create( paint > 0 ? $"marathon_{hash:x8}_{paint}" : $"marathon_{hash:x8}", Shader );
		if ( material is null ) return null;

		var tags = GearModelLoader.MaterialTextures( mount, hash );
		uint Slot( int i ) => i < tags.Length ? tags[i] : 0xFFFFFFFF;
		TigerTexture? Info( int i ) => mount.TextureInfo( Slot( i ) );

		uint color = 0xFFFFFFFF, normal = 0xFFFFFFFF, surface = 0xFFFFFFFF;
		bool environment = false;
		var baseColor = Vector3.One;

		if ( hash == EmptySticker ) return null;
		if ( (mount.TakeBake( hash, blended, paint ) ?? MaterialBake.Of( mount, hash, tags, blended, paint )) is { } bake ) return bake.Hidden ? null : Apply( mount, material, bake );
		if ( blended ) return null;
		if ( paint == 0 && Info( 0 ) is { Format: 99 } && Info( 1 ) is { Format: 98 } )
		{
			color = Slot( 0 );
			normal = Slot( 1 );
			if ( Info( 3 ) is { Format: 98 } ) surface = Slot( 3 );
			else if ( Info( 2 ) is { Format: 98 } ) surface = Slot( 2 );
		}
		else
		{
			var maps = new List<Map>();
			foreach ( var tag in tags )
				if ( mount.TextureInfo( tag ) is { } info && info.Width >= 32 && info.Height >= 32 ) maps.Add( new Map( tag, info, Average( mount, tag, info ) ) );

			// Small colour textures further down the table are noise and patterns, not the object's own.
			var c = maps.FirstOrDefault( m => m.IsColor && (m.Tag == tags[0] || (m.Info.Width >= 1024 && !m.IsMask)) );
			if ( c.Tag != 0 )
			{
				color = c.Tag;
				var s = maps.FirstOrDefault( m => m.IsEnvironmentSurface );
				if ( s.Tag != 0 ) { surface = s.Tag; environment = true; }
				var normals = maps.Where( m => m.IsNormal ).ToList();
				var n = normals.LastOrDefault( m => m.Fits( c ) );
				if ( n.Tag == 0 ) n = normals.LastOrDefault();
				if ( n.Tag != 0 ) normal = n.Tag;
				if ( maps.Count( m => m.Info.Format != 80 ) == 1 && c.Average.a < 0.9f )
				{
					material.Set( "MarkingSheet", 1f );
					baseColor = new Vector3( 0.214f );
				}
			}
		}

		var colorMap = mount.LoadTexture( color );
		material.Set( "Color", colorMap ?? Texture.White );
		if ( colorMap is null ) baseColor = new Vector3( tags.Length > 4 ? 0.2f : 0.05f );
		material.Set( "BaseColor", baseColor );

		var normalMap = mount.LoadTexture( normal );
		material.Set( "Normal", normalMap ?? Texture.White );
		material.Set( "HasNormal", normalMap is null ? 0f : 1f );

		var surfaceMap = mount.LoadTexture( surface );
		material.Set( "Surface", surfaceMap ?? Texture.White );
		material.Set( "HasSurface", surfaceMap is null ? 0f : 1f );
		material.Set( "SurfaceLayout", environment ? 1f : 0f );
		return material;
	}

	internal static Material Apply( MarathonMount mount, Material material, MaterialBake bake )
	{
		static Texture Load( byte[] file ) => file is null ? null : TextureLoader.FromDds( () => new MemoryStream( file ) );

		if ( bake.Cutout ) material.SetFeature( "F_CUTOUT", 1 );
		if ( bake.Blended ) material.SetFeature( "F_BLENDED", 1 );
		material.Set( "OpacityInRed", bake.OpacityInRed ? 1f : 0f );
		material.Set( "OpacityScale", bake.OpacityScale );
		material.Set( "OpacityOffset", bake.OpacityOffset );
		material.Set( "Color", Load( bake.ColorFile ) ?? mount.LoadTexture( bake.Color ) ?? Texture.White );
		material.Set( "BaseColor", bake.Scale );
		material.Set( "BaseOffset", bake.Offset );

		var normal = Load( bake.NormalFile ) ?? mount.LoadTexture( bake.Normal );
		material.Set( "Normal", normal ?? Texture.White );
		material.Set( "HasNormal", normal is null ? 0f : 1f );

		var surface = Load( bake.SurfaceFile ) ?? mount.LoadTexture( bake.Surface );
		material.Set( "Surface", surface ?? Texture.White );
		material.Set( "HasSurface", surface is null ? 0f : 1f );
		material.Set( "SurfaceLayout", bake.SurfaceFile is null ? 3f : 2f );
		material.Set( "MetalFit", bake.MetalFit );
		material.Set( "SmoothFit", bake.SmoothFit );
		material.Set( "GlowFit", bake.GlowFit );
		material.Set( "BaseRoughness", 1 - bake.Smoothness );
		material.Set( "BaseMetalness", bake.Metalness );
		material.Set( "BaseGlow", bake.Glow );
		return material;
	}

	static readonly Dictionary<uint, Color> _averages = new();

	/// <summary>Average of a block-compressed texture, from one of its small mips.</summary>
	static Color Average( MarathonMount mount, uint tag, TigerTexture info )
	{
		lock ( _averages ) if ( _averages.TryGetValue( tag, out var known ) ) return known;
		var average = mount.AverageColor( tag, info );
		lock ( _averages ) _averages[tag] = average;
		return average;
	}
}
