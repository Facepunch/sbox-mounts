using System;

namespace AssettoCorsa;

/// <summary>Builds a <see cref="Texture"/> from decoded image data.</summary>
static class TextureUtil
{
	/// <summary>Uploads ONLY the highest-resolution level. AC exporter mip chains proved
	/// unreliable in this pipeline (corrupted-looking levels at some distances);
	/// single-level sampling aliases at distance but is never wrong. The
	/// <paramref name="mips"/> parameter is retained for call-site compatibility.</summary>
	public static Texture Create( ImageData image, bool mips )
	{
		if ( !mips )
		{
			// Single highest level only (see summary).
			if ( image.Format != PixelFormat.Rgba8 )
			{
				var format = image.Format switch
				{
					PixelFormat.Dxt1 => ImageFormat.DXT1,
					PixelFormat.Dxt3 => ImageFormat.DXT3,
					_ => ImageFormat.DXT5,
				};
				return Texture.Create( image.Width, image.Height, format )
					.WithData( image.Mips[0] )
					.WithStaticUsage().Finish();
			}
			return Texture.Create( image.Width, image.Height )
				.WithData( image.Pixels )
				.WithStaticUsage().Finish();
		}

		// Mipmapped upload (detail textures, sampled at high repeat factors where
		// single-level sampling aliases badly): true chain if present, else generated.
		if ( image.Format != PixelFormat.Rgba8 && image.HasFullMipChain )
		{
			var format = image.Format switch
			{
				PixelFormat.Dxt1 => ImageFormat.DXT1,
				PixelFormat.Dxt3 => ImageFormat.DXT3,
				_ => ImageFormat.DXT5,
			};
			var total = 0;
			foreach ( var mip in image.Mips ) total += mip.Length;
			var data = new byte[total];
			var o = 0;
			foreach ( var mip in image.Mips )
			{
				Buffer.BlockCopy( mip, 0, data, o, mip.Length );
				o += mip.Length;
			}
			return Texture.Create( image.Width, image.Height, format )
				.WithData( data ).WithMips( image.Mips.Count )
				.WithStaticUsage().Finish();
		}
		if ( image.Format != PixelFormat.Rgba8 ) image = image.ToRgba();
		if ( image.Mips.Count > 1 )
		{
			var total = 0;
			foreach ( var mip in image.Mips ) total += mip.Length;
			var data = new byte[total];
			var o = 0;
			foreach ( var mip in image.Mips )
			{
				Buffer.BlockCopy( mip, 0, data, o, mip.Length );
				o += mip.Length;
			}
			return Texture.Create( image.Width, image.Height )
				.WithData( data ).WithMips( image.Mips.Count )
				.WithStaticUsage().Finish();
		}
		return Texture.Create( image.Width, image.Height )
			.WithData( image.Pixels ).WithMips()
			.WithStaticUsage().Finish();
	}
}


/// <summary>Decodes embedded/loose image bytes (DDS via <see cref="Dds"/>, everything else
/// via s&amp;box's <see cref="Bitmap"/>) into a <see cref="Texture"/>.
/// 1×1 images decode to null: generic exporters embed solid-color 1×1 placeholders
/// (some are pure blue) in place of real textures. With <paramref name="normalSwizzle"/>,
/// R and A channels are swapped: AC stores tangent normals RGB-packed (B≈Z, A unused),
/// while generic packing reads X from alpha and Y from green.</summary>
static class TextureDecode
{
	static readonly Sandbox.Diagnostics.Logger Log = new( "assettocorsa" );

	/// <summary>Uploads RGBA level 0 with self-generated mips whose alpha is rescaled per
	/// level so the fraction of texels passing <paramref name="reference"/> stays equal to
	/// level 0's — coverage-preserving mips for hard cutout (distant foliage thins by
	/// coverage instead of solidifying as averaged alpha exceeds the reference).</summary>
	/// <summary>Uploads level 0 only (no mip chain) for alpha-tested diffuse textures.
	/// Mip-averaged alpha defeats hard cutout at distance (every texel averages above
	/// the reference → solid fences; below → vanishing). Single-level sampling keeps
	/// per-pixel binary alpha at all distances: blades thin correctly by screen-door
	/// discarding, at the cost of distance shimmer (the usual alpha-test tradeoff —
	/// true alpha-to-coverage isn't exposed by the new shader system).</summary>
	static Texture UploadPreserved( byte[] rgba0, int width, int height, float reference )
	{
		var image = new ImageData { Width = width, Height = height, Format = PixelFormat.Rgba8 };
		image.Mips.Add( rgba0 );
		return TextureUtil.Create( image, false );
	}

	static void SwizzleNormal( byte[] rgba )
	{
		for ( int i = 0; i + 3 < rgba.Length; i += 4 )
			(rgba[i], rgba[i + 3]) = (rgba[i + 3], rgba[i]);
	}

	// Skia's JPEG header parser recurses per scan segment and has crashed the
	// process (stack-buffer overrun) on malformed/progressive files fed during
	// parallel thumbnail generation. Validate structure before handing bytes to
	// Bitmap.CreateFromBytes, and serialize the decode itself.
	static readonly object BitmapLock = new();

	static Bitmap CreateBitmapLocked( byte[] data )
	{
		lock ( BitmapLock ) return Bitmap.CreateFromBytes( data );
	}

	static bool LooksLikeSafeJpeg( byte[] d )
	{
		if ( d.Length < 4 || d[0] != 0xFF || d[1] != 0xD8 ) return false;
		int pos = 2, sos = 0;
		while ( pos + 1 < d.Length )
		{
			if ( d[pos] != 0xFF ) return false;
			int marker = d[pos + 1];
			while ( marker == 0xFF && pos + 2 < d.Length ) { pos++; marker = d[pos + 1]; }
			if ( marker == 0xD9 ) return sos == 1;
			if ( marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7) ) { pos += 2; continue; }
			if ( pos + 3 >= d.Length ) return false;
			int segLen = (d[pos + 2] << 8) | d[pos + 3];
			if ( segLen < 2 || pos + 2 + segLen > d.Length ) return false;
			if ( marker >= 0xC0 && marker <= 0xCF && marker != 0xC4 && marker != 0xC8 && marker != 0xCC )
				if ( marker != 0xC0 && marker != 0xC1 ) return false;
			{
				if ( segLen < 7 ) return false;
				int h = (d[pos + 5] << 8) | d[pos + 6];
				int w = (d[pos + 7] << 8) | d[pos + 8];
				if ( w <= 0 || h <= 0 || w > 16384 || h > 16384 ) return false;
			}
			pos += 2 + segLen;
			if ( marker == 0xDA )
			{
				if ( ++sos > 1 ) return false;
				while ( pos + 1 < d.Length )
				{
					if ( d[pos] != 0xFF ) { pos++; continue; }
					int m2 = d[pos + 1];
					if ( m2 == 0x00 || m2 == 0xFF ) { pos += 2; continue; }
					if ( m2 >= 0xD0 && m2 <= 0xD7 ) { pos += 2; continue; }
					break;
				}
			}
		}
		return false;
	}

	public static Texture FromImageBytes( byte[] data, string logName, bool normalSwizzle = false, float preserveAlphaRef = -1f, bool wantMips = false )
	{
		if ( data is null || data.Length == 0 ) return null;
		try
		{
			if ( data.Length >= 4 && data[0] == 'D' && data[1] == 'D' && data[2] == 'S' && data[3] == ' ' )
			{
				var image = Dds.Decode( data );
				if ( image is not null && (image.Width <= 0 || image.Width > 16384 || image.Height <= 0 || image.Height > 16384) ) image = null;
				if ( image is not null && image.Width == 1 && image.Height == 1 ) return null;
				// Cap resolution by dropping top mip levels: a 4096px source costs 4x the
				// decode/upload/VRAM of its 2048 level, and normal detail is barely visible
				// past 1024. Compressed data stays compressed; no re-encode needed.
				if ( image is not null )
				{
					var cap = normalSwizzle ? 1024 : 2048;
					while ( image.Mips.Count > 1 && Math.Max( image.Width, image.Height ) > cap )
					{
						image.Mips.RemoveAt( 0 );
						image.Width = Math.Max( 1, image.Width / 2 );
						image.Height = Math.Max( 1, image.Height / 2 );
					}
				}
				if ( image is not null && preserveAlphaRef >= 0f )
				{
					var rgba0 = image.ToRgba();
					return UploadPreserved( rgba0.Pixels, rgba0.Width, rgba0.Height, preserveAlphaRef );
				}
				if ( image is not null && normalSwizzle )
				{
					var rgba = image.ToRgba();
					foreach ( var mip in rgba.Mips ) SwizzleNormal( mip );
					return TextureUtil.Create( rgba, wantMips );
				}
				var texture = image is null ? null : TextureUtil.Create( image, wantMips );
				if ( texture is not null ) return texture;
				// fall through to Bitmap: s&box/WIC may handle DDS variants Dds rejects (e.g. DX10)
			}

			if ( data.Length >= 2 && data[0] == 0xFF && data[1] == 0xD8 && !LooksLikeSafeJpeg( data ) )
			{
				Log.Trace( $"[assettocorsa] Rejected malformed JPEG texture {logName}" );
				return null;
			}

			using var bitmap = CreateBitmapLocked( data );
			if ( bitmap is null ) return null;
			if ( bitmap.Width == 1 && bitmap.Height == 1 ) return null;
			var pixels = bitmap.GetPixels32();
			var bytes = new byte[pixels.Length * 4];
			for ( int i = 0; i < pixels.Length; i++ )
			{
				bytes[i * 4] = pixels[i].r;
				bytes[i * 4 + 1] = pixels[i].g;
				bytes[i * 4 + 2] = pixels[i].b;
				bytes[i * 4 + 3] = pixels[i].a;
			}
			if ( normalSwizzle ) SwizzleNormal( bytes );
			if ( preserveAlphaRef >= 0f ) return UploadPreserved( bytes, bitmap.Width, bitmap.Height, preserveAlphaRef );
			var tb = Texture.Create( bitmap.Width, bitmap.Height ).WithData( bytes );
			if ( wantMips ) tb = tb.WithMips();
			return tb.WithStaticUsage().Finish();
		}
		catch ( Exception e )
		{
			Log.Trace( $"[assettocorsa] Failed to decode texture {logName}: {e.Message}" );
			return null;
		}
	}

	/// <summary>Decodes image bytes at <paramref name="offset"/> in a stream, reading only
	/// what will be used: for compressed DDS the dropped top mip levels (see the caps in
	/// <see cref="FromImageBytes"/>) are never read from disk — on HDD that is most of a
	/// large texture's bytes. Non-DDS and uncompressed data take the full-read path.</summary>
	public static Texture FromStream( System.IO.Stream stream, long offset, long size, string logName, bool normalSwizzle = false, float preserveAlphaRef = -1f, bool wantMips = false )
	{
		try
		{
			var headerLen = (int)Math.Min( size, 148 );
			if ( headerLen < 128 ) return null;
			var header = new byte[headerLen];
			stream.Seek( offset, System.IO.SeekOrigin.Begin );
			stream.ReadExactly( header, 0, headerLen );

			bool IsDds() => header[0] == 'D' && header[1] == 'D' && header[2] == 'S' && header[3] == ' ';
			if ( !IsDds() ) return FromImageBytes( ReadAll( stream, offset, size ), logName, normalSwizzle, preserveAlphaRef, wantMips );

			var fourcc = System.Text.Encoding.ASCII.GetString( header, 84, 4 );
			var format = fourcc switch
			{
				"DXT1" => PixelFormat.Dxt1,
				"DXT3" => PixelFormat.Dxt3,
				"DXT5" => PixelFormat.Dxt5,
				_ => (PixelFormat?)null,
			};
			if ( format is null ) return FromImageBytes( ReadAll( stream, offset, size ), logName, normalSwizzle, preserveAlphaRef, wantMips );

			var w = (int)BitConverter.ToUInt32( header, 12 );
			var h = (int)BitConverter.ToUInt32( header, 16 );
			var mipCount = (int)BitConverter.ToUInt32( header, 28 );
			if ( w <= 0 || h <= 0 || mipCount <= 0 )
				return FromImageBytes( ReadAll( stream, offset, size ), logName, normalSwizzle, preserveAlphaRef, wantMips );

			var cap = normalSwizzle ? 1024 : 2048;
			long skip = 0;
			while ( mipCount > 1 && Math.Max( w, h ) > cap )
			{
				skip += ImageData.MipSize( format.Value, w, h );
				w = Math.Max( 1, w / 2 );
				h = Math.Max( 1, h / 2 );
				mipCount--;
			}
			if ( skip == 0 || 128 + skip >= size )
				return FromImageBytes( ReadAll( stream, offset, size ), logName, normalSwizzle, preserveAlphaRef, wantMips );

			// Synthetic DDS: original header patched to the capped size, followed by the
			// retained mip levels only.
			var head128 = new byte[128];
			Buffer.BlockCopy( header, 0, head128, 0, 128 );
			BitConverter.GetBytes( w ).CopyTo( head128, 12 );
			BitConverter.GetBytes( h ).CopyTo( head128, 16 );
			BitConverter.GetBytes( 1 ).CopyTo( head128, 28 );

			var tailLen = (int)Math.Min( (long)ImageData.MipSize( format.Value, w, h ), size - 128 - skip );
			var tail = new byte[tailLen];
			stream.Seek( offset + 128 + skip, System.IO.SeekOrigin.Begin );
			stream.ReadExactly( tail, 0, tailLen );

			var buffer = new byte[128 + tailLen];
			Buffer.BlockCopy( head128, 0, buffer, 0, 128 );
			Buffer.BlockCopy( tail, 0, buffer, 128, tailLen );
			return FromImageBytes( buffer, logName, normalSwizzle, preserveAlphaRef, wantMips );
		}
		catch ( Exception e )
		{
			Log.Trace( $"[assettocorsa] Failed to decode texture {logName}: {e.Message}" );
			return null;
		}
	}

	static byte[] ReadAll( System.IO.Stream stream, long offset, long size )
	{
		var bytes = new byte[checked((int)size)];
		stream.Seek( offset, System.IO.SeekOrigin.Begin );
		stream.ReadExactly( bytes, 0, bytes.Length );
		return bytes;
	}

	/// <summary>True when the image has both (near-)transparent and (near-)opaque pixels:
	/// evidence the material is cutout foliage/grass even when the kn5 AlphaTested flag
	/// is unset (many exporters leave it false; AC/CSP still cut out by texture alpha).
	/// Cheap paths only: BC3/BC2 alpha-block scan, BC1 1-bit scan, PNG alpha sampling.</summary>
	public static bool HasAlphaVariation( byte[] data )
	{
		if ( data is null || data.Length < 16 ) return false;
		try
		{
			if ( data[0] == 'D' && data[1] == 'D' && data[2] == 'S' && data[3] == ' ' )
				return DdsHasAlphaVariation( data );

			if ( data[0] == 0x89 && data[1] == 'P' && data[2] == 'N' && data[3] == 'G' )
			{
				using var bitmap = CreateBitmapLocked( data );
				if ( bitmap is null ) return false;
				var pixels = bitmap.GetPixels32();
				var opaque = 0; var transparent = 0; var sampled = 0;
				for ( int i = 0; i < pixels.Length; i += 16 )
				{
					sampled++;
					var a = (int)pixels[i].a;
					if ( a > 250 ) opaque++;
					else if ( a < 10 ) transparent++;
				}
				return IsAlphaEvidence( opaque, transparent, sampled );
			}
		}
		catch { return false; }
		return false;
	}

	/// <summary>Alpha evidence requires both substantial opaque and transparent coverage:
	/// AC textures often carry garbage/unused alpha (all-zero, or mid-range blend data
	/// like tyre textures at mean ≈0.37 with no opaque pixels) — cutting out on those
	/// would delete whole parts. Real cutout foliage has both populations large.</summary>
	static bool IsAlphaEvidence( long opaque, long transparent, long total )
	{
		if ( total <= 0 ) return false;
		var opaqueFrac = (double)opaque / total;
		var transparentFrac = (double)transparent / total;
		return opaqueFrac >= 0.05 && opaqueFrac <= 0.95 && transparentFrac >= 0.03;
	}

	static bool DdsHasAlphaVariation( byte[] data )
	{
		if ( data.Length < 128 ) return false;
		var w = BitConverter.ToUInt32( data, 16 );
		var h = BitConverter.ToUInt32( data, 12 );
		var fourcc = System.Text.Encoding.ASCII.GetString( data, 84, 4 );
		var blockCount = (long)Math.Max( 1, (w + 3) / 4 ) * Math.Max( 1, (h + 3) / 4 );
		var stride = Math.Max( 1, blockCount / 65536 );

		if ( fourcc is "DXT5" or "DXT4" )
		{
			long opaque = 0, transparent = 0, sampled = 0;
			for ( long b = 0; b < blockCount; b += stride )
			{
				var o = 128 + b * 16;
				if ( o + 8 > data.Length ) break;
				sampled++;
				if ( Math.Min( data[o], data[o + 1] ) > 250 ) opaque++;
				else if ( Math.Max( data[o], data[o + 1] ) < 10 ) transparent++;
			}
			return IsAlphaEvidence( opaque, transparent, sampled );
		}

		if ( fourcc is "DXT3" or "DXT2" )
		{
			long opaque = 0, transparent = 0, sampled = 0;
			for ( long b = 0; b < blockCount; b += stride )
			{
				var o = 128 + b * 16;
				if ( o + 8 > data.Length ) break;
				for ( int k = 0; k < 8; k += 2 )
				{
					sampled += 2;
					if ( (data[o + k] & 0x0f) == 15 ) opaque++;
					else if ( (data[o + k] & 0x0f) == 0 ) transparent++;
					if ( (data[o + k] >> 4) == 15 ) opaque++;
					else if ( (data[o + k] >> 4) == 0 ) transparent++;
				}
			}
			return IsAlphaEvidence( opaque, transparent, sampled );
		}

		if ( fourcc == "DXT1" )
		{
			long opaque = 0, transparent = 0, sampled = 0;
			for ( long b = 0; b < blockCount; b += stride )
			{
				var o = 128 + b * 8;
				if ( o + 8 > data.Length ) break;
				var c0 = (uint)(data[o] | (data[o + 1] << 8));
				var c1 = (uint)(data[o + 2] | (data[o + 3] << 8));
				sampled += 16;
				if ( c0 > c1 ) { opaque += 16; continue; }
				var idx = (uint)(data[o + 4] | (data[o + 5] << 8) | (data[o + 6] << 16) | (data[o + 7] << 24));
				for ( int i = 0; i < 16; i++ )
				{
					if ( ((idx >> (2 * i)) & 3) == 3 ) transparent++;
					else opaque++;
				}
			}
			return IsAlphaEvidence( opaque, transparent, sampled );
		}

		return false;
	}
}
