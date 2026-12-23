using BlackOps2.Formats;

namespace BlackOps2;

// The finish of upgraded guns. The game has a shader for it: the pattern repeats across the gun and brings its own colour
// and shine. Where the gun keeps its own relief, that is the detail on the pattern here.
sealed partial class MaterialCache
{
	const uint FinishColor = 0xA0AB1041, FinishShine = 0x8C297E80, FinishBumps = 0x07E6DF0D, GunShine = 0x34ECCCB3;
	const uint CrystalBumps = 0x59D30D0F;
	/// <summary>What everything reflects at least.</summary>
	const float LeastShine = 0.04f;
	/// <summary>A crystal reflects this much, and that sharply.</summary>
	const float CrystalShine = 0.25f, CrystalGloss = 0.8f;

	/// <summary>A gun's material with a finish on it.</summary>
	public Material Get( ZoneMaterial source, GunFinish.Look look )
	{
		if ( look is null ) return Get( source );
		source = host.Resolve( source );
		var to = host.Resolve( look.To );
		if ( to is null ) return Get( source );
		var name = $"{source.Name}+{to.Name[(to.Name.LastIndexOf( '/' ) + 1)..]}";
		lock ( _lock )
		{
			if ( !_materials.TryGetValue( name, out var material ) ) _materials[name] = material = Create( name, source, to, look );
			return material;
		}
	}

	/// <summary>Work out a finish ahead of time. Safe on any thread.</summary>
	public void Prepare( ZoneMaterial source, GunFinish.Look look )
	{
		Prepare( source );
		if ( look is null || host.Resolve( source ) is not { } gun || host.Resolve( look.To ) is not { } to ) return;
		foreach ( var (key, make, _) in Pictures( gun, to, look ) )
		{
			lock ( _lock )
				if ( _textures.ContainsKey( key ) || _decoded.ContainsKey( key ) ) continue;
			if ( make() is { } made ) _decoded[key] = made;
		}
		PrepareGlow( to );
	}

	(string Key, Func<Decoded> Make, string Slot)[] Pictures( ZoneMaterial gun, ZoneMaterial to, GunFinish.Look look )
	{
		return
		[
			($"{to.Name}#finish", () => FinishColors( to ), "g_tColor"),
			($"{to.Name}#finish{look.Bumps}/{look.OwnGloss}{(look.OwnGloss > 0 ? gun.Name : "")}", () => FinishRelief( gun, to, look ), "g_tNormal")
		];
	}

	Material Create( string name, ZoneMaterial gun, ZoneMaterial to, GunFinish.Look look )
	{
		var material = Material.Create( $"mount://{host.Ident}/materials/{name}.vmat", "shaders/standard.shader", false );
		material.Attributes.Set( "NeedsLightProbe", true );
		material.Attributes.Set( "UsesBakedLightingFromProbe", true );
		// How much of a metal it is comes with the colour
		material.SetFeature( "F_METALNESS_TEXTURE", 1 );
		material.Set( "g_vTexCoordScale", new Vector2( look.TileX, look.TileY ) );
		material.Set( "g_tAmbientOcclusion", Texture.White );
		foreach ( var (key, make, slot) in Pictures( gun, to, look ) )
			material.Set( slot, Take( key, make, slot == "g_tNormal" ) ?? (slot == "g_tNormal" ? FlatNormal : Texture.White) );
		if ( look.OwnBumps && Load( Pick( gun, NormalSemantic, NormalSlots ), true ) is { } own )
		{
			material.SetFeature( "F_DETAIL_TEXTURE", 3 );
			material.Set( "g_tNormalDetail", own );
			material.Set( "g_tDetailMask", Texture.White );
			material.Set( "g_flDetailBlendFactor", 1f );
			material.Set( "g_flDetailBlendToFull", 1f );
			material.Set( "g_flDetailNormalStrength", 1f );
			material.Set( "g_vDetailTexCoordScale", new Vector2( 1, 1 ) );
		}
		return material;
	}

	static ZoneImage ImageIn( ZoneMaterial material, uint slot ) => material.Textures.FirstOrDefault( x => x.Slot == slot && x.Image is not null ).Image;

	/// <summary>A picture that can be read anywhere, repeating.</summary>
	sealed record Tile( int Width, int Height, byte[] Data )
	{
		public float At( int x, int y, int size, int channel ) => Data[(y * Height / size % Height * Width + x * Width / size % Width) * 4 + channel] / 255f;
	}

	Tile TileOf( ZoneMaterial material, uint slot ) => ImageIn( material, slot ) is { } image && host.ReadImage( image ) is { } pixels ? new( pixels.Width, pixels.Height, TextureDecoder.ToRgba( pixels ) ) : null;

	static byte ToByte( float value ) => (byte)(Math.Clamp( value, 0, 1 ) * 255 + 0.5f);
	static byte ToScreen( float light ) => ToByte( light <= 0.0031308f ? light * 12.92f : 1.055f * MathF.Pow( light, 1 / 2.4f ) - 0.055f );

	/// <summary>The game has one colour for a surface and one for what it reflects, s&amp;box one colour and how much of a metal it is.</summary>
	Decoded FinishColors( ZoneMaterial to )
	{
		if ( IsCrystal( to ) )
		{
			byte crystal = ToScreen( CrystalShine );
			return new( 1, 1, [crystal, crystal, crystal, 255] );
		}
		if ( TileOf( to, FinishColor ) is not { } color ) return null;
		var shine = TileOf( to, FinishShine );
		int size = Math.Max( color.Width, shine?.Width ?? 0 );
		var data = new byte[size * size * 4];
		var (matte, bright) = (new float[3], new float[3]);
		for ( int y = 0; y < size; y++ )
			for ( int x = 0; x < size; x++ )
			{
				for ( int c = 0; c < 3; c++ )
				{
					matte[c] = MathF.Pow( color.At( x, y, size, c ), 2 );
					bright[c] = shine is null ? LeastShine : MathF.Pow( shine.At( x, y, size, c ), 2 );
				}
				float most = bright.Max(), rest = matte.Max();
				float metal = Math.Clamp( (most - LeastShine) / MathF.Max( most + rest - LeastShine, 0.001f ), 0, 1 );
				int at = (y * size + x) * 4;
				for ( int c = 0; c < 3; c++ ) data[at + c] = ToScreen( matte[c] + MathF.Max( 0, bright[c] - LeastShine * (1 - metal) ) );
				data[at + 3] = ToByte( metal );
			}
		return new( size, size, data );
	}

	/// <summary>Its relief, and how rough it is.</summary>
	Decoded FinishRelief( ZoneMaterial gun, ZoneMaterial to, GunFinish.Look look )
	{
		var bumps = TileOf( to, FinishBumps ) ?? TileOf( to, CrystalBumps );
		float height = look.Bumps * Setting( to, "NormalHeight", 1 );
		var shine = TileOf( to, FinishShine );
		if ( bumps is null && shine is null ) return null;
		float own = 0;
		if ( look.OwnGloss > 0 && TileOf( gun, GunShine ) is { } gloss )
		{
			for ( int i = 3; i < gloss.Data.Length; i += 4 ) own += gloss.Data[i];
			own /= gloss.Data.Length / 4 * 255f;
		}
		int size = Math.Max( bumps?.Width ?? 0, shine?.Width ?? 0 );
		var data = new byte[size * size * 4];
		for ( int y = 0; y < size; y++ )
			for ( int x = 0; x < size; x++ )
			{
				// The game stores slopes of up to two
				float right = bumps is null ? 0 : (bumps.At( x, y, size, 0 ) * 4.015748f - 2.015748f) * height;
				float down = bumps is null ? 0 : (bumps.At( x, y, size, 1 ) * 4.015748f - 2.015748f) * height;
				float scale = 1 / (MathF.Abs( right ) + MathF.Abs( down ) + 1);
				float smooth = shine is null ? CrystalGloss : MathX.Lerp( shine.At( x, y, size, 3 ), own, look.OwnGloss );
				int at = (y * size + x) * 4;
				data[at] = ToByte( ((right + down) * scale + 1) / 2 );
				data[at + 1] = ToByte( ((right - down) * scale + 1) / 2 );
				// From how sharp the game's highlights are
				data[at + 2] = ToByte( MathF.Pow( 2 / (MathF.Pow( 2, smooth * 13 ) + 2), 0.25f ) );
				data[at + 3] = 255;
			}
		return new( size, size, data );
	}
}
