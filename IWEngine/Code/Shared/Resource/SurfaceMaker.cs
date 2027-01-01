namespace IWEngine;

/// <summary>A picture that's ready to upload, with its smaller versions.</summary>
/// <param name="Block">How many rows of the picture come together.</param>
sealed record PackedPicture( int Width, int Height, byte[][] Levels, ImageFormat Format, int Block )
{
	/// <summary>A picture as plain colours, whose smaller versions the engine makes.</summary>
	public static PackedPicture Plain( int width, int height, byte[] data, bool linear = false ) => new( width, height, [data], linear ? ImageFormat.RGBA8888_LINEAR : ImageFormat.RGBA8888, 1 );

	/// <summary>A colour picture in the same blocks that the game has it in, or null when it isn't in any that the engine takes.</summary>
	public static PackedPicture Blocks( Pixels pixels ) => !CanStay( pixels ) || pixels.Format == PixelFormat.Bc5 ? null : new( pixels.Width, pixels.Height, All( pixels ).Select( x => x.Data ).ToArray(),
		pixels.Format switch { PixelFormat.Dxt1 => ImageFormat.DXT1_ONEBITALPHA, PixelFormat.Dxt3 => ImageFormat.DXT3, _ => ImageFormat.DXT5 }, 4 );

	/// <summary>Bumps the way the engine's standard shader wants them, as small as the game has them where that's possible.</summary>
	/// <param name="across">In which channel their sideways part is.</param>
	public static PackedPicture Bumps( Pixels pixels, int across, byte rough ) => !CanStay( pixels ) ? Plain( pixels.Width, pixels.Height, PackBumps( pixels, across, rough ), true )
		: new( pixels.Width, pixels.Height, All( pixels ).Select( x => Bc7.Pack( PackBumps( x, across, rough ), x.Width, x.Height, rough ) ).ToArray(), ImageFormat.BC7, 4 );

	static IEnumerable<Pixels> All( Pixels pixels ) => pixels.Smaller.Prepend( pixels );
	/// <summary>Those without smaller versions are pictures that are always as large.</summary>
	static bool CanStay( Pixels pixels ) => pixels.IsPacked && pixels.Width % 4 == 0 && pixels.Height % 4 == 0 && (pixels.Smaller.Length > 0 || pixels.Width <= 4);

	/// <summary>The standard shader wants a hemi-octahedral normal in red and green, and roughness in blue.</summary>
	static byte[] PackBumps( Pixels p, int across, byte rough )
	{
		var data = TextureDecoder.ToRgba( p );
		for ( int i = 0; i < data.Length; i += 4 )
		{
			float x = data[i + across] / 127.5f - 1, y = data[i + 1] / 127.5f - 1;
			float z = MathF.Sqrt( MathF.Max( 0, 1 - x * x - y * y ) );
			float scale = 1 / MathF.Max( MathF.Abs( x ) + MathF.Abs( y ) + z, 0.0001f );
			(x, y) = (x * scale, y * scale);
			data[i] = (byte)Math.Clamp( (x + y + 1) * 127.5f + 0.5f, 0, 255 );
			data[i + 1] = (byte)Math.Clamp( (x - y + 1) * 127.5f + 0.5f, 0, 255 );
			(data[i + 2], data[i + 3]) = (rough, 255);
		}
		return data;
	}

	public Texture Upload( string name = null )
	{
		var maker = Texture.Create( Width, Height, Format );
		if ( name is not null ) maker = maker.WithName( name );
		return Levels.Length > 1 ? maker.WithMipSource( Levels.Length, Fill ).Finish() : Block == 1 ? maker.WithData<byte>( Levels[0] ).WithMips().Finish() : maker.WithData<byte>( Levels[0] ).Finish();
	}

	/// <summary>The graphics card asks for the levels it wants, and may do so again after it had to drop some.</summary>
	void Fill( TextureMipRequest wanted )
	{
		foreach ( var level in wanted.Mips )
		{
			var data = Levels[level.Level];
			int rows = Math.Max( 1, (level.Height + Block - 1) / Block ), row = data.Length / rows;
			for ( int i = 0; i < rows; i++ ) data.AsSpan( i * row, row ).CopyTo( level.Data[(i * level.RowPitch)..] );
		}
	}
}

/// <summary>What materials of all games are made with.</summary>
static class SurfaceMaker
{
	/// <summary>A material that gets the light of the level it's in.</summary>
	public static Material Create( string path )
	{
		var material = Material.Create( path, "shaders/standard.shader", false );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		return material;
	}

	/// <summary>Make it give off light by itself.</summary>
	/// <param name="most">How much of it.</param>
	public static void Shine( Material material, Texture light, float most = 1 )
	{
		material.SetFeature( "F_SELF_ILLUM", 1 );
		material.Set( "g_tSelfIllumMask", light );
		material.Set( "g_flSelfIllumAlbedoFactor", 1f );
		material.Set( "g_flSelfIllumScale", most );
		material.Set( "g_flSelfIllumBrightness", 0f );
		material.Set( "g_vSelfIllumTint", Vector3.One );
	}

	/// <summary>Put the light on it that a map has painted, so that only the sun and lamps that move are added to that.</summary>
	/// <param name="light">How bright it is, by the second place of each vertex.</param>
	public static void Light( Material material, Texture light )
	{
		Shine( material, light );
		material.SetFeature( "F_SECONDARY_UV", 1 );
		material.Set( "g_bUseSecondaryUvForSelfIllum", true );
		// What the rest of the world gives off is already in there
		material.Set( "g_tAmbientOcclusion", Texture.Black );
	}

	/// <summary>The standard shader can't add. So black becomes clear, and the rest covers as much as it would have added.</summary>
	public static void Brighten( byte[] data )
	{
		for ( int i = 0; i < data.Length; i += 4 )
		{
			byte most = Math.Max( data[i], Math.Max( data[i + 1], data[i + 2] ) );
			for ( int c = 0; c < 3; c++ ) data[i + c] = (byte)(most == 0 ? 0 : data[i + c] * 255 / most);
			data[i + 3] = RealLight.Share( most );
		}
	}

	/// <summary>A picture of a single colour.</summary>
	public static Texture Dot( byte r, byte g, byte b, byte a, bool linear = false ) => Texture.Create( 1, 1, linear ? ImageFormat.RGBA8888_LINEAR : ImageFormat.RGBA8888 ).WithData( new[] { r, g, b, a } ).Finish();
}
