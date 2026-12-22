using System;
using System.Buffers.Binary;
using Respawn.Oodle;

namespace Respawn;

/// <summary>
/// Decodes Apex Legends UI Image Atlas (<c>uiia</c> v2) assets from RPaks, including:
/// - Tiled 1920x1080 map loadscreens (format 0xC3: 32x32 tiles at 31px stride mixing BC1 0x40 and BC7 0x41 tiles)
/// - Full-resolution HD HUD icons from <c>ui.rpak</c> + <c>pc_all.starpak</c> (formats 0xDE RTech-compressed tiled BC7/BC1,
///   0xDA RTech-compressed packed 32x32 BC7, 0xEE Oodle/raw, and inline permanent BC7 mip fallback at CPU+0x40)
/// - Standalone flat BC7 UI icons (format 0xC2).
/// </summary>
internal static class ApexUiImage
{
	private static readonly uint Uiia = RPakFile.FourCC( "uiia" );

	/// <summary>Loads a map's <c>&lt;mapName&gt;_loadscreen.rpak</c> and decodes it into a crisp 480x270 thumbnail texture.</summary>
	public static Texture LoadMapThumbnail( BaseFileSystem fileSystem, string pakPath, string name )
	{
		if ( fileSystem is null || string.IsNullOrEmpty( pakPath ) || !fileSystem.FileExists( pakPath ) )
			return null;

		try
		{
			var pak = new RPakFile( fileSystem, pakPath );
			foreach ( var asset in pak.Assets )
			{
				if ( asset.Type != Uiia || !asset.Cpu.IsValid || asset.HeaderSize < 0x20 )
					continue;
				var header = pak.Read( asset.Header, asset.HeaderSize );
				var fmt = header[0x12];
				int width = BinaryPrimitives.ReadUInt16LittleEndian( header[0x18..] );
				int height = BinaryPrimitives.ReadUInt16LittleEndian( header[0x1A..] );
				if ( width <= 0 || height <= 0 || width > 4096 || height > 4096 )
					continue;

				var cpuAvail = pak.PageSize( asset.Cpu.Index ) - asset.Cpu.Offset;
				if ( cpuAvail <= 0x44 )
					continue;
				var cpu = pak.Read( asset.Cpu, cpuAvail );

				if ( fmt == 0xC3 )
					return DecodeTiledLoadscreen( cpu, width, height, name );
				if ( fmt == 0xC2 )
					return DecodeFlatBc7( cpu, width, height, name );
			}
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException )
		{
			Log.Trace( $"Apex Legends: failed loading loadscreen {pakPath}: {e.Message}" );
		}
		return null;
	}

	/// <summary>
	/// Decodes a real Apex Legends HUD / UI icon (<c>uiia</c> v2) from <c>ui.rpak</c> (and its StarPak when streamed)
	/// into a crisp full-alpha RGBA8888 <see cref="Texture"/>.
	/// </summary>
	public static Texture LoadUiIcon( BaseFileSystem fileSystem, RPakFile uiPak, RPakFile.Asset asset, string resourceName )
	{
		if ( fileSystem is null || uiPak is null || !asset.Cpu.IsValid || asset.HeaderSize < 0x20 )
			return null;

		try
		{
			var header = uiPak.Read( asset.Header, asset.HeaderSize );
			var fmt = header[0x12];
			int fullW = BinaryPrimitives.ReadUInt16LittleEndian( header[0x18..] );
			int fullH = BinaryPrimitives.ReadUInt16LittleEndian( header[0x1A..] );
			if ( fullW <= 0 || fullH <= 0 || fullW > 8192 || fullH > 8192 )
				return null;

			var cpuAvail = uiPak.PageSize( asset.Cpu.Index ) - asset.Cpu.Offset;
			if ( cpuAvail < 0x44 )
				return null;
			var cpu = uiPak.Read( asset.Cpu, cpuAvail );

			// Streamed and non-streamed ui.rpak HUD icon header at CPU+0x20:
			// +0x20 u16 croppedW, +0x22 u16 croppedH, +0x24 u16 permW, +0x26 u16 permH, +0x40 inline permanent/full mip.
			int cropW = BinaryPrimitives.ReadUInt16LittleEndian( cpu[0x20..] );
			int cropH = BinaryPrimitives.ReadUInt16LittleEndian( cpu[0x22..] );
			int permW = BinaryPrimitives.ReadUInt16LittleEndian( cpu[0x24..] );
			int permH = BinaryPrimitives.ReadUInt16LittleEndian( cpu[0x26..] );
			int targetW = cropW is > 0 and <= 8192 ? cropW : fullW;
			int targetH = cropH is > 0 and <= 8192 ? cropH : fullH;

			// Trimmed sprite placement inside the full logical fullW x fullH canvas from header+0x20 usefulPosBox:
			// usefulPosBox = (-posX / fullW, -posY / fullH, (posX + cropW) / fullW, (posY + cropH) / fullH).
			var hasMargins = false;
			var marginU0 = 0f;
			var marginV0 = 0f;
			if ( header.Length >= 0x30 && (targetW < fullW || targetH < fullH) )
			{
				var u0 = BinaryPrimitives.ReadSingleLittleEndian( header[0x20..] );
				var v0 = BinaryPrimitives.ReadSingleLittleEndian( header[0x24..] );
				var u1 = BinaryPrimitives.ReadSingleLittleEndian( header[0x28..] );
				var v1 = BinaryPrimitives.ReadSingleLittleEndian( header[0x2C..] );
				if ( float.IsFinite( u0 ) && float.IsFinite( v0 ) && float.IsFinite( u1 ) && float.IsFinite( v1 )
					&& u0 <= 0.001f && v0 <= 0.001f && u1 >= -u0 - 0.001f && v1 >= -v0 - 0.001f && u1 <= 1.02f && v1 <= 1.02f )
				{
					hasMargins = true;
					marginU0 = u0;
					marginV0 = v0;
				}
			}

			Texture FinishIcon( byte[] rgba, int srcW, int srcH )
			{
				if ( rgba is null )
					return null;
				if ( !hasMargins )
					return Texture.Create( srcW, srcH ).WithName( resourceName ).WithData( rgba ).WithMips().Finish();

				var scaleX = srcW / (float)targetW;
				var scaleY = srcH / (float)targetH;
				var canvasW = Math.Clamp( (int)MathF.Round( fullW * scaleX ), srcW, 2048 );
				var canvasH = Math.Clamp( (int)MathF.Round( fullH * scaleY ), srcH, 2048 );
				if ( canvasW == srcW && canvasH == srcH )
					return Texture.Create( srcW, srcH ).WithName( resourceName ).WithData( rgba ).WithMips().Finish();

				var posX = Math.Clamp( (int)MathF.Round( -marginU0 * canvasW ), 0, canvasW - srcW );
				var posY = Math.Clamp( (int)MathF.Round( -marginV0 * canvasH ), 0, canvasH - srcH );
				var canvas = new byte[canvasW * canvasH * 4];
				var rowBytes = srcW * 4;
				for ( var y = 0; y < srcH; y++ )
					Buffer.BlockCopy( rgba, y * rowBytes, canvas, ((posY + y) * canvasW + posX) * 4, rowBytes );
				return Texture.Create( canvasW, canvasH ).WithName( resourceName ).WithData( canvas ).WithMips().Finish();
			}

			// Standalone non-streamed formats (no StarPak: 0x02/0xC2 flat/morton single-tile, 0x03/0xC3 tiled in CPU page).
			var isBc1Fmt = (fmt & 0x03) == 1;
			if ( fmt is 0xC2 or 0x02 or 0x42 or 0x82 )
				return FinishIcon( DecodeMortonOrLinearMipRgba( cpu[0x40..], targetW, targetH, isBc1Fmt ), targetW, targetH );
			if ( fmt is 0xC3 or 0x03 )
				return FinishIcon( DecodeTiledFullResRgba( cpu[0x40..], targetW, targetH ), targetW, targetH );

			// 1. Try decoding the crisp full-resolution HD image from StarPak or OptStarPak (RTech-compressed 0x10/0x50/0x90/0xD0,
			//    uncompressed 0x00/0xC0, or Oodle).
			Texture TryStarPak( long spOff, int spIdx, string[] pakList )
			{
				if ( spOff < 0 || spIdx < 0 || pakList is null || spIdx >= pakList.Length )
					return null;
				var starPakPath = pakList[spIdx].Replace( '\\', '/' );
				if ( !fileSystem.FileExists( starPakPath ) )
					return null;
				var starData = TryReadStarPakDecompressed( fileSystem, starPakPath, spOff, fmt, targetW, targetH );
				if ( starData is null )
					return null;
				var isTiled = (fmt & 0x04) != 0;
				var rgba = isTiled
					? DecodeTiledFullResRgba( starData, targetW, targetH )
					: DecodePackedTilesRgba( starData, targetW, targetH, isBc1Fmt );
				return FinishIcon( rgba, targetW, targetH );
			}
			if ( TryStarPak( asset.OptStarpakDataOffset, asset.OptStarpakIndex, uiPak.OptStarPaks ) is { } optTex )
				return optTex;
			if ( TryStarPak( asset.StarpakDataOffset, asset.StarpakIndex, uiPak.StarPaks ) is { } starTex )
				return starTex;

			// 2. Rock-solid fallback: decode the inline uncompressed permanent mip at CPU+0x40 (always valid, respects BC1 vs BC7 & Morton!).
			if ( permW is >= 4 and <= 512 && permH is >= 4 and <= 512 )
			{
				var avail = cpu.Length - 0x40;
				if ( avail >= 8 )
					return FinishIcon( DecodeMortonOrLinearMipRgba( cpu[0x40..], permW, permH, isBc1Fmt ), permW, permH );
			}
		}
		catch ( Exception e ) when ( e is IOException or InvalidDataException or NotSupportedException or ArgumentException )
		{
			Log.Trace( $"Apex Legends: failed decoding UI icon {resourceName}: {e.Message}" );
		}
		return null;
	}

	private static byte[] TryReadStarPakDecompressed( BaseFileSystem fs, string starPakPath, long offset, byte fmt, int w, int h )
	{
		try
		{
			// Estimate max compressed chunk size needed (tiled 32x32 BC7 icons are typically 4KB–96KB compressed).
			var tilesX = Math.Max( 1, (w + 30) / 31 );
			var tilesY = Math.Max( 1, (h + 30) / 31 );
			var rawEstimate = tilesX * tilesY * 1024 + tilesX * tilesY * 4 + 4096;
			var readSize = Math.Clamp( rawEstimate, 16384, 1024 * 1024 );

			using var stream = fs.OpenRead( starPakPath );
			if ( offset < 0 || offset >= stream.Length )
				return null;
			var avail = (int)Math.Min( readSize, stream.Length - offset );
			if ( avail < 32 )
				return null;

			var compressed = new byte[avail + RTechDecompressor.Padding];
			stream.Position = offset;
			stream.ReadExactly( compressed.AsSpan( 0, avail ) );

			// Compression bits are (fmt & 0x30):
			// 0x00 = uncompressed raw stream in StarPak (e.g. 0x0A/0x0D/0x0E/0xCA/0xCD/0xCE)
			// 0x10 = Respawn RTech LZR compressed (e.g. 0x1A/0x1D/0x1E/0x5A/0x5E/0x9A/0x9E/0xDA/0xDD/0xDE)
			// 0x20 = Respawn LZR2 (2-state interleaved rANS + LZ77) compressed (e.g. 0x2A/0x2D/0x2E/0xEA/0xED/0xEE)
			// 0x30 = Oodle compressed
			var compKind = fmt & 0x30;
			if ( compKind == 0x00 )
				return compressed.AsSpan( 0, avail ).ToArray();

			if ( compKind == 0x10 )
			{
				var maxOut = Math.Clamp( rawEstimate * 2, 65536, 4 * 1024 * 1024 );
				var decompressed = RTechDecompressor.Decompress( compressed, avail, 0, maxOut );
				var outLen = decompressed.Length - RTechDecompressor.Padding;
				return outLen > 0 ? decompressed.AsSpan( 0, outLen ).ToArray() : null;
			}

			if ( compKind == 0x20 )
			{
				var maxOut = Math.Clamp( rawEstimate * 2, 65536, 4 * 1024 * 1024 );
				return Lzr2Decompressor.Decompress( compressed, avail, maxOut );
			}

			if ( compKind == 0x30 && (compressed[0] == 0x8C || compressed[0] == 0xCC) )
			{
				var outBuf = new byte[rawEstimate];
				OodleDecompressor.Decompress( compressed.AsSpan( 0, avail ), outBuf, 0, outBuf.Length );
				return outBuf;
			}
		}
		catch
		{
			// Fall back cleanly to inline permanent BC7 mip.
		}
		return null;
	}

	/// <summary>
	/// Decodes a full-resolution tiled <c>uiia</c> buffer (table of uint32 entries at offset 0: 0x41 BC7 tile,
	/// 0x40 BC1 tile, 0x80 empty transparent tile, 0xC0 duplicate tile ref) into a full-alpha RGBA8888 texture!
	/// </summary>
	private static byte[] DecodeTiledFullResRgba( ReadOnlySpan<byte> buf, int width, int height )
	{
		const int tileStridePx = 31;
		var tilesX = Math.Max( 1, (width - 1 + tileStridePx - 1) / tileStridePx );
		var tilesY = Math.Max( 1, (height - 1 + tileStridePx - 1) / tileStridePx );
		var totalTiles = tilesX * tilesY;
		if ( totalTiles * 4 > buf.Length )
			return null;

		var rgba = new byte[width * height * 4];
		Span<Color32> blockPixels = stackalloc Color32[16];
		var decodedAny = false;

		for ( var ty = 0; ty < tilesY; ty++ )
		{
			for ( var tx = 0; tx < tilesX; tx++ )
			{
				var entry = BinaryPrimitives.ReadUInt32LittleEndian( buf[((ty * tilesX + tx) * 4)..] );
				for ( int depth = 0; entry >> 24 == 0xC0 && depth < 16; depth++ )
				{
					var reference = (int)(entry & 0xFFFFFF);
					if ( reference >= ty * tilesX + tx ) break;
					entry = BinaryPrimitives.ReadUInt32LittleEndian( buf[(reference * 4)..] );
				}
				var kind = entry >> 24;
				if ( kind == 0x80 )
					continue; // Solid transparent tile (RGBA already 0).
				var isBc1 = kind == 0x40;
				var isBc7 = kind == 0x41;
				if ( !isBc1 && !isBc7 )
					continue;
				var dataOfs = (int)(entry & 0xFFFFFF);
				var blockBytes = isBc1 ? 8 : 16;
				if ( dataOfs < 0 || dataOfs + 64 * blockBytes > buf.Length )
					continue;

				var tileOriginX = tx * tileStridePx;
				var tileOriginY = ty * tileStridePx;
				decodedAny = true;

				for ( var by = 0; by < 8; by++ )
				{
					for ( var bx = 0; bx < 8; bx++ )
					{
						var mortonIdx = Spread( bx ) | (Spread( by ) << 1);
						var blk = buf.Slice( dataOfs + mortonIdx * blockBytes, blockBytes );
						if ( isBc7 )
							Bc7.DecodeBlock( blk, blockPixels );
						else
							DecodeBc1Block( blk, blockPixels );

						var basePy = tileOriginY + by * 4;
						var basePx = tileOriginX + bx * 4;
						for ( var py = 0; py < 4; py++ )
						{
							var oy = basePy + py;
							if ( oy < 0 || oy >= height ) continue;
							for ( var px = 0; px < 4; px++ )
							{
								var ox = basePx + px;
								if ( ox < 0 || ox >= width ) continue;
								var p = blockPixels[py * 4 + px];
								var dst = (oy * width + ox) * 4;
								rgba[dst] = p.r;
								rgba[dst + 1] = p.g;
								rgba[dst + 2] = p.b;
								rgba[dst + 3] = p.a;
							}
						}
					}
				}
			}
		}

		return decodedAny ? rgba : null;
	}

	/// <summary>
	/// Decodes a packed 32x32 Morton-ordered BC7/BC1 stream (formats 0x1A/0xDA/0xCA/0xEA, no tile table) using
	/// Respawn's 31px tile stride (1px clamp border on each edge) into a full-alpha RGBA8888 buffer.
	/// </summary>
	private static byte[] DecodePackedTilesRgba( ReadOnlySpan<byte> buf, int width, int height, bool isBc1 )
	{
		var blockBytes = isBc1 ? 8 : 16;
		var tileBytes = 64 * blockBytes;
		const int tileStridePx = 31;
		var tilesX = Math.Max( 1, (width - 1 + tileStridePx - 1) / tileStridePx );
		var tilesY = Math.Max( 1, (height - 1 + tileStridePx - 1) / tileStridePx );
		var packedNeeded = tilesX * tilesY * tileBytes;
		if ( buf.Length < packedNeeded )
		{
			// Try 32px stride if exact match
			tilesX = Math.Max( 1, (width + 31) / 32 );
			tilesY = Math.Max( 1, (height + 31) / 32 );
			packedNeeded = tilesX * tilesY * tileBytes;
			if ( buf.Length >= packedNeeded )
				return DecodePackedTilesWithStrideRgba( buf, width, height, tilesX, tilesY, 32, isBc1 );

			// Linear BC7/BC1 fallback
			var bxCount = (width + 3) / 4;
			var byCount = (height + 3) / 4;
			if ( buf.Length >= bxCount * byCount * blockBytes )
				return DecodeLinearBlocksRgba( buf, width, height, isBc1 );
			return null;
		}
		return DecodePackedTilesWithStrideRgba( buf, width, height, tilesX, tilesY, tileStridePx, isBc1 );
	}

	private static byte[] DecodePackedTilesWithStrideRgba( ReadOnlySpan<byte> buf, int width, int height, int tilesX, int tilesY, int stridePx, bool isBc1 )
	{
		var blockBytes = isBc1 ? 8 : 16;
		var tileBytes = 64 * blockBytes;
		var rgba = new byte[width * height * 4];
		Span<Color32> blockPixels = stackalloc Color32[16];
		for ( var ty = 0; ty < tilesY; ty++ )
		{
			for ( var tx = 0; tx < tilesX; tx++ )
			{
				var tileOfs = (ty * tilesX + tx) * tileBytes;
				for ( var by = 0; by < 8; by++ )
				{
					for ( var bx = 0; bx < 8; bx++ )
					{
						var mortonIdx = Spread( bx ) | (Spread( by ) << 1);
						var blk = buf.Slice( tileOfs + mortonIdx * blockBytes, blockBytes );
						if ( isBc1 ) DecodeBc1Block( blk, blockPixels );
						else Bc7.DecodeBlock( blk, blockPixels );

						var basePy = ty * stridePx + by * 4;
						var basePx = tx * stridePx + bx * 4;
						for ( var py = 0; py < 4; py++ )
						{
							var oy = basePy + py;
							if ( oy < 0 || oy >= height ) continue;
							for ( var px = 0; px < 4; px++ )
							{
								var ox = basePx + px;
								if ( ox < 0 || ox >= width ) continue;
								var p = blockPixels[py * 4 + px];
								var dst = (oy * width + ox) * 4;
								rgba[dst] = p.r;
								rgba[dst + 1] = p.g;
								rgba[dst + 2] = p.b;
								rgba[dst + 3] = p.a;
							}
						}
					}
				}
			}
		}
		return rgba;
	}

	private static byte[] DecodeLinearBlocksRgba( ReadOnlySpan<byte> buf, int width, int height, bool isBc1 )
	{
		var bxCount = (width + 3) / 4;
		var byCount = (height + 3) / 4;
		var blockBytes = isBc1 ? 8 : 16;
		var rgba = new byte[width * height * 4];
		Span<Color32> blockPixels = stackalloc Color32[16];
		for ( var by = 0; by < byCount; by++ )
		{
			for ( var bx = 0; bx < bxCount; bx++ )
			{
				var blk = buf.Slice( (by * bxCount + bx) * blockBytes, blockBytes );
				if ( isBc1 ) DecodeBc1Block( blk, blockPixels );
				else Bc7.DecodeBlock( blk, blockPixels );
				for ( var py = 0; py < 4; py++ )
				{
					var oy = by * 4 + py;
					if ( oy >= height ) continue;
					for ( var px = 0; px < 4; px++ )
					{
						var ox = bx * 4 + px;
						if ( ox >= width ) continue;
						var p = blockPixels[py * 4 + px];
						var dst = (oy * width + ox) * 4;
						rgba[dst] = p.r;
						rgba[dst + 1] = p.g;
						rgba[dst + 2] = p.b;
						rgba[dst + 3] = p.a;
					}
				}
			}
		}
		return rgba;
	}

	private static byte[] DecodeMortonOrLinearMipRgba( ReadOnlySpan<byte> buf, int width, int height, bool isBc1 )
	{
		// Respawn uiia v2 non-streamed (0x02/0xC2/0x42/0x82) and inline permanent mips of ALL sizes
		// (e.g. 64x6 pulse_lmg_single_ammo_line = 3x1 tiles = 3072B) are stored as packed 32x32 Morton tiles at 31px stride!
		return DecodePackedTilesRgba( buf, width, height, isBc1 );
	}

	/// <summary>
	/// Decodes a tiled uiia (0xC3) into a quarter-resolution (1 pixel per 4x4 block, e.g. 480x270 for 1920x1080) RGBA8888 texture.
	/// Tiles are 32x32 pixels (8x8 blocks) arranged at 31px stride (1px clamp border on each edge) in a uint32 table starting at cpu+0x40.
	/// </summary>
	private static Texture DecodeTiledLoadscreen( ReadOnlySpan<byte> cpu, int width, int height, string name )
	{
		const int tableStart = 0x40;
		const int tileStridePx = 31;
		var tilesX = (width - 1 + tileStridePx - 1) / tileStridePx;
		var tilesY = (height - 1 + tileStridePx - 1) / tileStridePx;
		var totalTiles = tilesX * tilesY;
		if ( tableStart + totalTiles * 4 > cpu.Length )
			return null;

		var outW = Math.Max( 1, (width + 3) / 4 );
		var outH = Math.Max( 1, (height + 3) / 4 );
		var rgba = new byte[outW * outH * 4];

		for ( var ty = 0; ty < tilesY; ty++ )
		{
			for ( var tx = 0; tx < tilesX; tx++ )
			{
				var entry = BinaryPrimitives.ReadUInt32LittleEndian( cpu[(tableStart + (ty * tilesX + tx) * 4)..] );
				for ( int depth = 0; entry >> 24 == 0xC0 && depth < 16; depth++ )
				{
					var reference = (int)(entry & 0xFFFFFF);
					if ( reference >= ty * tilesX + tx ) break;
					entry = BinaryPrimitives.ReadUInt32LittleEndian( cpu[(tableStart + reference * 4)..] );
				}
				var kind = entry >> 24;
				var dataOfs = tableStart + (int)(entry & 0xFFFFFF);
				var isBc1 = kind == 0x40;
				var isBc7 = kind == 0x41;
				if ( !isBc1 && !isBc7 )
					continue;
				var blockBytes = isBc1 ? 8 : 16;
				if ( dataOfs < 0 || dataOfs + 64 * blockBytes > cpu.Length )
					continue;

				var tileOriginX = tx * tileStridePx;
				var tileOriginY = ty * tileStridePx;

				for ( var by = 0; by < 8; by++ )
				{
					var py = tileOriginY + by * 4 + 2;
					if ( py >= height ) continue;
					var oy = py / 4;
					if ( oy >= outH ) continue;

					for ( var bx = 0; bx < 8; bx++ )
					{
						var px = tileOriginX + bx * 4 + 2;
						if ( px >= width ) continue;
						var ox = px / 4;
						if ( ox >= outW ) continue;

						int index = Spread( bx ) | (Spread( by ) << 1);
						var blk = cpu.Slice( dataOfs + index * blockBytes, blockBytes );
						var (r, g, b) = isBc1 ? DecodeBc1Average( blk ) : DecodeBc7Average( blk );
						var dst = (oy * outW + ox) * 4;
						rgba[dst] = r;
						rgba[dst + 1] = g;
						rgba[dst + 2] = b;
						rgba[dst + 3] = 255;
					}
				}
			}
		}

		return new Texture2DBuilder()
			.WithName( name )
			.WithFormat( ImageFormat.RGBA8888 )
			.WithSize( outW, outH )
			.WithData( rgba )
			.WithStaticUsage()
			.Finish();
	}

	private static Texture DecodeFlatBc7( ReadOnlySpan<byte> cpu, int width, int height, string name )
	{
		const int dataStart = 0x40;
		var blocksX = (width + 3) / 4;
		var blocksY = (height + 3) / 4;
		var needed = blocksX * blocksY * 16;
		if ( dataStart + needed > cpu.Length )
			return null;
		return new Texture2DBuilder()
			.WithName( name )
			.WithFormat( ImageFormat.BC7 )
			.WithSize( blocksX * 4, blocksY * 4 )
			.WithData( cpu.Slice( dataStart, needed ).ToArray() )
			.WithStaticUsage()
			.Finish();
	}

	private static void DecodeBc1Block( ReadOnlySpan<byte> blk, Span<Color32> output )
	{
		var c0 = BinaryPrimitives.ReadUInt16LittleEndian( blk );
		var c1 = BinaryPrimitives.ReadUInt16LittleEndian( blk[2..] );
		var r0 = (byte)(((c0 >> 11) & 31) * 255 / 31);
		var g0 = (byte)(((c0 >> 5) & 63) * 255 / 63);
		var b0 = (byte)((c0 & 31) * 255 / 31);
		var r1 = (byte)(((c1 >> 11) & 31) * 255 / 31);
		var g1 = (byte)(((c1 >> 5) & 63) * 255 / 63);
		var b1 = (byte)((c1 & 31) * 255 / 31);
		Span<Color32> pal = stackalloc Color32[4];
		pal[0] = new Color32( r0, g0, b0, 255 );
		pal[1] = new Color32( r1, g1, b1, 255 );
		if ( c0 > c1 )
		{
			pal[2] = new Color32( (byte)((2 * r0 + r1) / 3), (byte)((2 * g0 + g1) / 3), (byte)((2 * b0 + b1) / 3), 255 );
			pal[3] = new Color32( (byte)((r0 + 2 * r1) / 3), (byte)((g0 + 2 * g1) / 3), (byte)((b0 + 2 * b1) / 3), 255 );
		}
		else
		{
			pal[2] = new Color32( (byte)((r0 + r1) >> 1), (byte)((g0 + g1) >> 1), (byte)((b0 + b1) >> 1), 255 );
			pal[3] = new Color32( 0, 0, 0, 0 );
		}
		var bits = BinaryPrimitives.ReadUInt32LittleEndian( blk[4..] );
		for ( var i = 0; i < 16; i++ )
			output[i] = pal[(int)((bits >> (i * 2)) & 3u)];
	}

	private static (byte R, byte G, byte B) DecodeBc1Average( ReadOnlySpan<byte> blk )
	{
		Span<Color32> pixels = stackalloc Color32[16];
		DecodeBc1Block( blk, pixels );
		int rSum = 0, gSum = 0, bSum = 0;
		foreach ( var p in pixels )
		{
			rSum += p.r; gSum += p.g; bSum += p.b;
		}
		return ((byte)(rSum >> 4), (byte)(gSum >> 4), (byte)(bSum >> 4));
	}

	private static int Spread( int v ) => (v & 1) | ((v & 2) << 1) | ((v & 4) << 2);

	private static (byte R, byte G, byte B) DecodeBc7Average( ReadOnlySpan<byte> blk )
	{
		Span<Color32> pixels = stackalloc Color32[16];
		Bc7.DecodeBlock( blk, pixels );
		int r = 0, g = 0, b = 0;
		foreach ( var p in pixels )
		{
			r += p.r; g += p.g; b += p.b;
		}
		return ((byte)(r / 16), (byte)(g / 16), (byte)(b / 16));
	}
}
