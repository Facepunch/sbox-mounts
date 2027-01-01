namespace Unity;

/// <summary>The part of a decal material's textures that projectors show, which repeats where it goes past an edge.</summary>
internal readonly record struct DecalPart( ObjectRef Material, Vector2 Scale, Vector2 Bias )
{
	/// <summary>The texture whose alpha is the decal's shape, which every other one needs.</summary>
	public static ObjectRef ColorOf( MaterialData material )
	{
		var texture = material.Texture( material.Slot( MaterialData.Role.Color ) ?? "" );
		return texture.IsNull ? material.Textures.Values.Select( t => t.Texture ).FirstOrDefault( t => !t.IsNull ) : texture;
	}

	/// <summary>What a projector shows, or null when it has no texture or changes nothing that can be shown.</summary>
	public static DecalPart? Of( ObjectRef asset, MaterialData material, DecalData data )
	{
		bool color = material.Float( "_AffectAlbedo", 1 ) != 0;
		bool normal = material.Float( "_AffectNormal" ) != 0 && material.Slot( MaterialData.Role.Normal ) is not null;
		if ( !color && !normal || ColorOf( material ).IsNull ) return null;
		return new( asset, data.UvScale, data.UvBias );
	}
}

/// <summary>A decal resource for each part of a material that projectors show, one unit across, so scenes using it save.</summary>
internal sealed class DecalPartLoader( DecalPart part ) : ResourceLoader<GameMount>
{
	/// <summary>The widest a part gets, in pixels. Larger parts come from a smaller mip.</summary>
	const int Largest = 512;

	/// <summary>Makes an output pixel from the texture's, where the part is tiled and where it isn't.</summary>
	delegate void Convert( Color32 pixel, Color32 untiled, Span<byte> output );

	protected override object Load()
	{
		var material = new MaterialData( part.Material.Open() );
		// Some shaders read the colour texture as masks, which the game says how to colour, often tiled across the part.
		var (tiling, colorOf, bumpiness) = Host.DecalColor( material ) ?? (Vector2.One, null, 1);
		Convert copy = colorOf is null ? Copy : ( pixel, untiled, output ) =>
		{
			var c = colorOf( pixel, untiled );
			output[0] = c.r;
			output[1] = c.g;
			output[2] = c.b;
			output[3] = c.a;
		};
		// Colours the game makes from the texture read it as data.
		if ( Crop( DecalPart.ColorOf( material ), null, copy, $"{Path}/color", tiling, colorOf is null ) is not { } color ) return null;
		var definition = new DecalDefinition { ColorTexture = color.Texture, Width = 1, Height = 1 };
		// A decal that only changes the surface under it still needs its colour, for the shape.
		if ( material.Float( "_AffectAlbedo", 1 ) == 0 ) definition.ColorMix = 0;

		if ( material.Float( "_AffectNormal" ) != 0 )
			definition.NormalTexture = Crop( material.Texture( material.Slot( MaterialData.Role.Normal ) ?? "" ), color.Size, ( pixel, _, output ) => Normal( pixel, bumpiness, output ), $"{Path}/normal", tiling, false )?.Texture;

		if ( material.Float( "_AffectMetal" ) != 0 || material.Float( "_AffectSmoothness" ) != 0 || material.Float( "_AffectAO" ) != 0 )
		{
			// The mask has metalness in red, occlusion in green and smoothness in alpha, each spread over a range.
			Vector2 metal = new( material.Float( "_MetallicRemapMin" ), material.Float( "_MetallicRemapMax", 1 ) );
			Vector2 occlusion = new( material.Float( "_AORemapMin" ), material.Float( "_AORemapMax", 1 ) );
			Vector2 smooth = new( material.Float( "_SmoothnessRemapMin" ), material.Float( "_SmoothnessRemapMax", 1 ) );
			static byte Remap( Vector2 range, byte value ) => (byte)Math.Clamp( (range.x + (range.y - range.x) * value / 255f) * 255, 0, 255 );
			definition.RoughMetalOcclusionTexture = Crop( material.Texture( material.Slot( MaterialData.Role.Mask ) ?? "" ), color.Size, ( pixel, _, output ) =>
			{
				output[0] = (byte)(255 - Remap( smooth, pixel.a ));
				output[1] = Remap( metal, pixel.r );
				output[2] = Remap( occlusion, pixel.g );
				output[3] = 255;
			}, $"{Path}/rmo", tiling, false )?.Texture;
		}
		return definition;
	}

	static void Copy( Color32 pixel, Color32 untiled, Span<byte> output )
	{
		output[0] = pixel.r;
		output[1] = pixel.g;
		output[2] = pixel.b;
		output[3] = pixel.a;
	}

	/// <summary>Normal maps keep X in red, or in alpha with red at one, and Y in green. The rest of the normal follows from those.</summary>
	static void Normal( Color32 pixel, float bumpiness, Span<byte> output )
	{
		// Green points up the texture, in Unity and in these decals, so the part being made top row first keeps it.
		float x = (pixel.r / 255f * (pixel.a / 255f) * 2 - 1) * bumpiness, y = (pixel.g / 255f * 2 - 1) * bumpiness;
		float z = MathF.Sqrt( Math.Max( 1 - x * x - y * y, 0 ) );
		output[0] = (byte)((x * 0.5f + 0.5f) * 255);
		output[1] = (byte)((y * 0.5f + 0.5f) * 255);
		output[2] = (byte)((z * 0.5f + 0.5f) * 255);
		output[3] = 255;
	}

	/// <summary>
	/// The part cut from a texture at <paramref name="size"/>, or its own size up to the limit, tiled <paramref name="tiling"/>
	/// times, and decoded as colour or data by <paramref name="gamma"/> where it was saved as the other.
	/// </summary>
	(Texture Texture, (int Width, int Height) Size)? Crop( ObjectRef asset, (int Width, int Height)? size, Convert convert, string name, Vector2 tiling, bool gamma )
	{
		if ( asset.IsNull || Host.LoadTexture( asset ) is not { IsValid: true } source ) return null;
		var curve = TextureData.IsGammaEncoded( asset ) is { } srgb && srgb != gamma ? srgb ? Decode : Encode : null;
		float wide = MathF.Abs( part.Scale.x * tiling.x ) * source.Width, tall = MathF.Abs( part.Scale.y * tiling.y ) * source.Height;
		// A tiled part is as many textures wide, so it gets more pixels, for the same detail in each.
		int limit = Math.Min( Largest * (int)MathF.Ceiling( Math.Max( 1, Math.Max( MathF.Abs( tiling.x ), MathF.Abs( tiling.y ) ) ) ), 2048 );
		float largest = size is { } wanted ? Math.Max( wanted.Width, wanted.Height ) : limit;
		int mip = 0;
		while ( mip < source.Mips - 1 && Math.Max( wide, tall ) > largest * 2 - 1 )
		{
			mip++;
			wide /= 2;
			tall /= 2;
		}
		while ( mip < source.Mips - 1 && Math.Max( wide, tall ) > limit )
		{
			mip++;
			wide /= 2;
			tall /= 2;
		}
		var image = Host.DecalImage( asset, mip, source );
		if ( image.Pixels is not { Length: > 0 } pixels || pixels.Length < image.Width * image.Height ) return null;

		var (width, height) = size ?? (Math.Clamp( (int)MathF.Round( wide ), 1, limit ), Math.Clamp( (int)MathF.Round( tall ), 1, limit ));
		var data = new byte[width * height * 4];
		for ( int y = 0; y < height; y++ )
		{
			// Unity counts up from the bottom row, which comes first in its pixels. The part is made top row first.
			float v = part.Bias.y + part.Scale.y * (y + 0.5f) / height;
			int row = Wrap( v * tiling.y, image.Height ) * image.Width, untiledRow = Wrap( v, image.Height ) * image.Width;
			int output = (height - 1 - y) * width * 4;
			for ( int x = 0; x < width; x++, output += 4 )
			{
				float u = part.Bias.x + part.Scale.x * (x + 0.5f) / width;
				Color32 pixel = pixels[row + Wrap( u * tiling.x, image.Width )], untiled = pixels[untiledRow + Wrap( u, image.Width )];
				if ( curve is not null )
				{
					pixel = new( curve[pixel.r], curve[pixel.g], curve[pixel.b], pixel.a );
					untiled = new( curve[untiled.r], curve[untiled.g], curve[untiled.b], untiled.a );
				}
				convert( pixel, untiled, data.AsSpan( output, 4 ) );
			}
		}
		var texture = Texture.Create( width, height, ImageFormat.RGBA8888 ).WithName( name ).WithData( data ).WithMips().Finish();
		return (texture, (width, height));
	}

	static readonly byte[] Decode = Curve( c => c <= 0.04045f ? c / 12.92f : MathF.Pow( (c + 0.055f) / 1.055f, 2.4f ) );
	static readonly byte[] Encode = Curve( c => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow( c, 1 / 2.4f ) - 0.055f );
	static byte[] Curve( Func<float, float> f ) => Enumerable.Range( 0, 256 ).Select( i => (byte)Math.Clamp( MathF.Round( f( i / 255f ) * 255 ), 0, 255 ) ).ToArray();

	static int Wrap( float t, int size ) => Math.Min( (int)((t - MathF.Floor( t )) * size ), size - 1 );
}

/// <summary>Places decals where a map has high definition decal projectors.</summary>
internal sealed class DecalBuilder( GameMount mount )
{
	readonly Dictionary<ObjectRef, MaterialData> materials = [];
	uint placed;

	public void Add( SceneNode node, DecalData data, GameObject parent )
	{
		if ( data.Material.Class != ClassId.Material ) return;
		if ( !materials.TryGetValue( data.Material, out var material ) )
			materials[data.Material] = material = new( data.Material.Open() );
		if ( DecalPart.Of( data.Material, material, data ) is not { } part || mount.LoadDecal( part ) is not { } definition ) return;

		node.World.TryDecompose( out var transform );
		// Unity's X and Y are across the decal and its Z is the depth it projects through, which is forward here.
		// A mirrored projector's matrix can come apart with its minus sign on any axis, its depth's included.
		var scale = data.InheritsScale ? new Vector3( MathF.Abs( transform.Scale.x ), MathF.Abs( transform.Scale.y ), MathF.Abs( transform.Scale.z ) ) : Vector3.One;
		var go = new GameObject( true, node.Name )
		{
			Parent = parent,
			WorldTransform = new( node.World.Transform( Space.Position( data.Pivot ) ), transform.Rotation )
		};
		var decal = go.AddComponent<Decal>();
		decal.Decals = [definition];
		decal.Size = new Vector2( data.Size.x * scale.y, data.Size.y * scale.z ) * Space.Scale;
		decal.Depth = Math.Max( data.Size.z * scale.x * Space.Scale, 1 );
		decal.Rotation = 0;
		// Off: high definition fades by the surface's shape between the projector's two angles, ours by its normal-mapped
		// normal on a fixed curve, which speckles decals over bumpy ground.
		decal.AttenuationAngle = 0;
		var color = material.Color( "_BaseColor", material.Color( "_Color", Color.White ) );
		decal.ColorTint = color.WithAlpha( color.a * data.Opacity * material.Float( "_DecalBlend", 1 ) );
		// Decals in the same order go over the ones placed before them, as a sign's numbers go over the sign.
		decal.SortLayer = (uint)Math.Clamp( material.Float( "_DrawOrder" ), 0, 255 ) << 16 | Math.Min( placed++, 0xFFFF );
		decal.Transient = false;
	}
}
