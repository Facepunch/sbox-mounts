using System;
using System.Buffers.Binary;
using System.Text;

namespace Source1;

/// <summary>
/// Managed DXBC/DXIL shader reflector (RDEF, ISGN, STAT and PSV0) for Apex Legends <c>shds</c>/<c>shdr</c>
/// shader assets. Reads the game's actual compiled vertex and pixel shader bindings to determine exact texture slot
/// roles, sky cubemaps, vertex-color tinting, constant gloss/specular overrides, unlit/atmosphere shaders, and UV usage.
/// </summary>
internal static class ApexDxbc
{
	private const uint MagicDxbc = 0x43425844; // "DXBC"
	private const uint ChunkRdef = 0x46454452; // "RDEF"
	private const uint ChunkIsgn = 0x4E475349; // "ISGN"
	private const uint ChunkIsg1 = 0x31475349; // "ISG1"
	private const uint SitTexture = 2;
	private const uint SrvDimTextureCube = 6;
	private const uint SvfUsed = 2;

	/// <summary>Reflected material shading metadata extracted from an Apex <c>shds</c> (VS + PS DXBC pair).</summary>
	internal sealed class ShaderProfile
	{
		/// <summary>Maps material texture slot index (bind point <c>tN</c>) to logical s&amp;box shader texture attribute.</summary>
		public Dictionary<int, string> TextureSlots { get; } = [];
		/// <summary>Raw HLSL/DXIL space-0 SRV names by bind slot (e.g. <c>albedoTexture</c>, <c>colorRampTexture</c>, <c>albedoMultiplyTexture</c>).</summary>
		public Dictionary<int, string> RawTextureNames { get; } = [];
		public bool HasReflectedTextures => TextureSlots.Count > 0 || RawTextureNames.Count > 0;
		public bool CubeAlbedo;
		public bool IsSpriteCard;
		public bool IsRefract;
		public bool HasAlbedoMultiply;
		public bool VertexReadsRgb;
		public bool PixelReadsVertexRgb;
		public bool PixelReadsVertexAlpha;
		public bool PixelReadsVertexAlphaOnly;
		public bool PixelHasNoVertexColor => !PixelReadsVertexRgb && !PixelReadsVertexAlpha;
		public bool HasLightingInputs;
		public bool ReadsDepthBuffer;
		public bool HasDistanceFade;
		public bool HasEdgeFade;
		public bool FixedGloss0;
		public bool FixedSpecular0;
		public bool FixedGloss1;
		public bool FixedSpecular1;
		public bool UsesUvTransform0;
		public bool UsesUvTransform1;
		public bool HasPixelIsgn;
		public bool PixelReadsUv0;
		public bool PixelHasNoUv0 => HasPixelIsgn && !PixelReadsUv0;
		public bool PixelReadsUv2;
		public bool UsesVertexColor => PixelReadsVertexRgb || (VertexReadsRgb && !PixelReadsVertexAlphaOnly && !PixelHasNoVertexColor);
		public bool HasDetail => TextureSlots.ContainsValue( "g_tDetail" ) || TextureSlots.ContainsValue( "g_tDetailNormal" );
		public bool HasDetail2 => TextureSlots.ContainsValue( "g_tDetail2" ) || TextureSlots.ContainsValue( "g_tDetailNormal2" );
		public bool HasUvDistortion2 => TextureSlots.ContainsValue( "g_tUvDistortion2" );
		public bool HasScatter => TextureSlots.ContainsValue( "g_tScatterThickness" );
		public bool HasTransmittanceTint => TextureSlots.ContainsValue( "g_tTransmittanceTint" );
		public bool HasAniso => TextureSlots.ContainsValue( "g_tAnisoSpecDir" );
		public bool HasIridescence => TextureSlots.ContainsValue( "g_tIridescenceRamp" );
		public bool HasEmissive2 => TextureSlots.ContainsValue( "g_tEmissive2" );
		public bool HasEmissiveMultiply2 => TextureSlots.ContainsValue( "g_tEmissiveMultiply2" );
		public bool HasOpacity2 => TextureSlots.ContainsValue( "g_tOpacity2" );
		public bool HasColorRamp => TextureSlots.ContainsValue( "g_tRamp" );
		public bool IsWater;
		public bool IsCloak;
	}

	private static string MapTextureRole( string name ) => name switch
	{
		"albedoTexture" or "baseTexture" or "waveAlbedoTexture" => "g_tColor",
		"normalTexture" or "waveNormalTexture" => "g_tNormal",
		"glossTexture" or "waveGlossTexture" => "g_tGloss",
		"specTexture" => "g_tSpecular",
		"emissiveTexture" or "causticsTexture" => "g_tEmissive",
		"emissive2Texture" => "g_tEmissive2",
		"aoTexture" => "g_tOcclusion",
		"ao2Texture" => "g_tR5Occlusion2",
		"cavity2Texture" => "g_tR5Cavity2",
		"cavityTexture" => "g_tCavity",
		"emissiveMultiplyTexture" => "g_tEmissiveMultiply",
		"emissiveMultiply2Texture" => "g_tEmissiveMultiply2",
		"uvDistortionTexture" => "g_tUvDistortion",
		"uvDistortion2Texture" => "g_tUvDistortion2",
		"detailTexture" or "waterDetailColTexture" => "g_tDetail",
		"albedoMultiplyTexture" => "g_tDetail",
		"detail2Texture" => "g_tDetail2",
		"detailNormalTexture" or "waterDetailNrmTexture" => "g_tDetailNormal",
		"detailNormal2Texture" => "g_tDetailNormal2",
		"opacityMultiplyTexture" => "g_tOpacity",
		"opacityMultiply2Texture" => "g_tOpacity2",
		"layerBlendTexture" => "g_tBlendMod",
		"albedo2Texture" or "foamAlbedoTexture" => "g_tColor2",
		"normal2Texture" or "foamNormalTexture" => "g_tNormal2",
		"gloss2Texture" => "g_tGloss2",
		"spec2Texture" => "g_tSpecular2",
		"scatterThicknessTexture" or "scatterThickness2Texture" => "g_tScatterThickness",
		"transmittanceTintTexture" or "transmittanceTint2Texture" => "g_tTransmittanceTint",
		"anisoSpecDirTexture" => "g_tAnisoSpecDir",
		"iridescenceRampTexture" => "g_tIridescenceRamp",
		"colorRampTexture" => "g_tRamp",
		"refractTexture" or "refractTintTexture" => "g_tRefract",
		_ => null,
	};

	/// <summary>Reflects an Apex vertex + pixel DXBC pair into a <see cref="ShaderProfile"/>.</summary>
	public static ShaderProfile Reflect( ReadOnlySpan<byte> vsDxbc, ReadOnlySpan<byte> psDxbc )
	{
		var profile = new ShaderProfile();
		if ( !vsDxbc.IsEmpty )
			ParseDxbc( vsDxbc, isPixel: false, profile );
		if ( !psDxbc.IsEmpty )
			ParseDxbc( psDxbc, isPixel: true, profile );
		return profile;
	}

	private static void ParseDxbc( ReadOnlySpan<byte> dxbc, bool isPixel, ShaderProfile profile )
	{
		if ( dxbc.Length < 36 || BinaryPrimitives.ReadUInt32LittleEndian( dxbc ) != MagicDxbc )
			return;
		var chunkCount = BinaryPrimitives.ReadUInt32LittleEndian( dxbc[28..] );
		if ( chunkCount == 0 || chunkCount > 64 || 32 + chunkCount * 4 > dxbc.Length )
			return;

		ReadOnlySpan<byte> stat = default, psv = default;
		for ( var i = 0; i < chunkCount; i++ )
		{
			var ofs = (int)BinaryPrimitives.ReadUInt32LittleEndian( dxbc[(32 + i * 4)..] );
			if ( ofs < 32 || ofs + 8 > dxbc.Length )
				continue;
			var fourcc = BinaryPrimitives.ReadUInt32LittleEndian( dxbc[ofs..] );
			var size = (int)BinaryPrimitives.ReadUInt32LittleEndian( dxbc[(ofs + 4)..] );
			if ( size <= 0 || ofs + 8 + size > dxbc.Length )
				continue;
			var data = dxbc.Slice( ofs + 8, size );

			if ( fourcc == 0x54415453 ) stat = data;
			else if ( fourcc == 0x30565350 ) psv = data;
			else if ( fourcc == ChunkRdef && isPixel )
				ParsePixelRdef( data, profile );
			else if ( fourcc == ChunkIsgn )
				ParseIsgn( data, isPixel, isV1: false, profile );
			else if ( fourcc == ChunkIsg1 )
				ParseIsgn( data, isPixel, isV1: true, profile );
		}
		if ( isPixel && !stat.IsEmpty && psv.Length >= 12 )
			ParseDxilBindings( stat, psv, profile );
	}

	// STAT lists SRV names in declaration order. PSV0 carries their register ranges,
	// including engine resources interleaved with the material's own slots.
	private static void ParseDxilBindings( ReadOnlySpan<byte> stat, ReadOnlySpan<byte> psv, ShaderProfile profile )
	{
		var size = BinaryPrimitives.ReadInt32LittleEndian( psv );
		if ( size < 0 || size > psv.Length - 12 ) return;
		psv = psv[(size + 4)..];
		var count = BinaryPrimitives.ReadInt32LittleEndian( psv );
		var stride = BinaryPrimitives.ReadInt32LittleEndian( psv[4..] );
		if ( stride < 16 || count <= 0 || count > (psv.Length - 8) / stride ) return;
		var names = ApexDxil.Names( stat );
		foreach ( var n in names )
		{
			if ( n is "CBufSpriteCardArray" or "CBufSpriteCard" ) profile.IsSpriteCard = true;
			else if ( n is "CBufRefractStatic" or "refractTexture" ) profile.IsRefract = true;
			else if ( n is "CBufWaterStatic" or "CBufWaterMapData" or "waveAlbedoTexture" ) profile.IsWater = true;
			else if ( n is "CBufCloak" ) profile.IsCloak = true;
		}
		int index = names.IndexOf( "ps" );
		if ( index < 0 ) return;
		for ( int i = 0; i < count; i++ )
		{
			var record = psv[(8 + i * stride)..];
			if ( BinaryPrimitives.ReadInt32LittleEndian( record ) is < 3 or > 5 ) continue;
			if ( ++index >= names.Count ) return;
			var name = names[index];
			if ( name is "s_globalLights" or "lightmapTexture0" or "CSMDepthAtlasTexture" )
				profile.HasLightingInputs = true;
			else if ( name is "depthBuffer" or "depthTexture" )
				profile.ReadsDepthBuffer = true;
			else if ( name is "lightingTexture" or "colorRampTexture" )
				profile.IsSpriteCard = true;
			else if ( name == "refractTexture" )
				profile.IsRefract = true;
			if ( BinaryPrimitives.ReadInt32LittleEndian( record[4..] ) != 0 ) continue;
			var slot = BinaryPrimitives.ReadInt32LittleEndian( record[8..] );
			if ( slot is >= 0 and < 32 )
			{
				profile.RawTextureNames[slot] = name;
				if ( name == "albedoMultiplyTexture" )
					profile.HasAlbedoMultiply = true;
				if ( MapTextureRole( name ) is { } role )
				{
					profile.TextureSlots[slot] = role;
					if ( role == "g_tColor" && stride >= 20 && BinaryPrimitives.ReadInt32LittleEndian( record[16..] ) == 5 )
						profile.CubeAlbedo = true;
				}
			}
		}
	}

	private static void ParsePixelRdef( ReadOnlySpan<byte> data, ShaderProfile profile )
	{
		if ( data.Length < 28 )
			return;
		var cbCount = (int)BinaryPrimitives.ReadUInt32LittleEndian( data );
		var cbOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian( data[4..] );
		var rbCount = (int)BinaryPrimitives.ReadUInt32LittleEndian( data[8..] );
		var rbOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian( data[12..] );
		var targetVer = BinaryPrimitives.ReadUInt16LittleEndian( data[16..] );

		// 1. Parse texture & lighting resource bindings.
		if ( rbCount > 0 && rbCount <= 256 && rbOffset >= 0 && rbOffset + rbCount * 32 <= data.Length )
		{
			for ( var i = 0; i < rbCount; i++ )
			{
				var r = data.Slice( rbOffset + i * 32, 32 );
				var nameOfs = (int)BinaryPrimitives.ReadUInt32LittleEndian( r );
				var inputType = BinaryPrimitives.ReadUInt32LittleEndian( r[4..] );
				var dim = BinaryPrimitives.ReadUInt32LittleEndian( r[12..] );
				var bindPoint = (int)BinaryPrimitives.ReadUInt32LittleEndian( r[20..] );
				var bindCount = (int)BinaryPrimitives.ReadUInt32LittleEndian( r[24..] );
				var name = ReadAscii( data, nameOfs );
				if ( string.IsNullOrEmpty( name ) )
					continue;

				// Detect lit vs unlit pixel shaders by whether they sample any engine lighting buffer/map.
				if ( name.Contains( "light", StringComparison.OrdinalIgnoreCase )
					|| name.Contains( "irradiance", StringComparison.OrdinalIgnoreCase )
					|| name.Contains( "shadow", StringComparison.OrdinalIgnoreCase )
					|| name.Contains( "cubemap", StringComparison.OrdinalIgnoreCase )
					|| name.Contains( "radiance", StringComparison.OrdinalIgnoreCase ) )
				{
					profile.HasLightingInputs = true;
				}

				if ( name is "depthBuffer" or "depthTexture" )
					profile.ReadsDepthBuffer = true;
				if ( name is "colorRampTexture" or "lightingTexture" )
					profile.IsSpriteCard = true;
				if ( name == "refractTexture" )
					profile.IsRefract = true;

				if ( inputType == SitTexture && bindCount == 1 && bindPoint is >= 0 and < 36 )
				{
					profile.RawTextureNames[bindPoint] = name;
					if ( name == "albedoMultiplyTexture" )
						profile.HasAlbedoMultiply = true;
					if ( bindPoint == 0 && dim == SrvDimTextureCube && name == "albedoTexture" )
						profile.CubeAlbedo = true;
					if ( MapTextureRole( name ) is { } attr )
						profile.TextureSlots[bindPoint] = attr;
				}
			}
		}

		// 2. Parse CBufUberStatic used variables (perfGloss, perfSpecColor, fades, UV transforms).
		var varStride = targetVer >= 0x500 ? 40 : 24;
		if ( cbCount > 0 && cbCount <= 32 && cbOffset >= 0 && cbOffset + cbCount * 24 <= data.Length )
		{
			for ( var c = 0; c < cbCount; c++ )
			{
				var cb = data.Slice( cbOffset + c * 24, 24 );
				var cbName = ReadAscii( data, (int)BinaryPrimitives.ReadUInt32LittleEndian( cb ) );
				if ( cbName != "CBufUberStatic" )
					continue;
				var varCount = (int)BinaryPrimitives.ReadUInt32LittleEndian( cb[4..] );
				var varOfs = (int)BinaryPrimitives.ReadUInt32LittleEndian( cb[8..] );
				if ( varCount <= 0 || varCount > 256 || varOfs < 0 || varOfs + varCount * varStride > data.Length )
					continue;

				for ( var v = 0; v < varCount; v++ )
				{
					var vr = data.Slice( varOfs + v * varStride, varStride );
					var uFlags = BinaryPrimitives.ReadUInt32LittleEndian( vr[12..] );
					if ( (uFlags & SvfUsed) == 0 )
						continue;
					var vName = ReadAscii( data, (int)BinaryPrimitives.ReadUInt32LittleEndian( vr ) );
					switch ( vName )
					{
						case "c_L0_perfSpecColor": profile.FixedSpecular0 = true; break;
						case "c_L0_perfGloss": profile.FixedGloss0 = true; break;
						case "c_L1_perfSpecColor": profile.FixedSpecular1 = true; break;
						case "c_L1_perfGloss": profile.FixedGloss1 = true; break;
						case "c_alphaDistanceFadeScale": profile.HasDistanceFade = true; break;
						case "c_alphaEdgeFadeExponent": profile.HasEdgeFade = true; break;
						case "c_uv1RotScaleX": profile.UsesUvTransform0 = true; break;
						case "c_uv2RotScaleX": profile.UsesUvTransform1 = true; break;
					}
				}
			}
		}
	}

	private static void ParseIsgn( ReadOnlySpan<byte> data, bool isPixel, bool isV1, ShaderProfile profile )
	{
		if ( data.Length < 8 )
			return;
		var count = (int)BinaryPrimitives.ReadUInt32LittleEndian( data );
		var stride = isV1 ? 32 : 24;
		if ( count <= 0 || count > 64 || 8 + count * stride > data.Length )
			return;
		if ( isPixel )
			profile.HasPixelIsgn = true;

		for ( var i = 0; i < count; i++ )
		{
			var e = data.Slice( 8 + i * stride, stride );
			var baseOfs = isV1 ? 4 : 0;
			var nameOfs = (int)BinaryPrimitives.ReadUInt32LittleEndian( e[baseOfs..] );
			var semIndex = BinaryPrimitives.ReadUInt32LittleEndian( e[(baseOfs + 4)..] );
			var mask = e[baseOfs + 20];
			var rwMask = e[baseOfs + 21];
			var name = ReadAscii( data, nameOfs );
			if ( string.IsNullOrEmpty( name ) )
				continue;

			if ( !isPixel && semIndex == 0 && name.Equals( "COLOR", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( (rwMask & 7) != 0 )
					profile.VertexReadsRgb = true;
			}
			else if ( isPixel && semIndex == 0 && name.Equals( "TEXCOORD", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( (rwMask & 3) != 0 )
					profile.PixelReadsUv0 = true;
			}
			else if ( isPixel && semIndex == 1 && name.Equals( "TEXCOORD", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( (rwMask & 0xF) != 0 )
					profile.PixelReadsUv2 = true;
			}
			else if ( isPixel && semIndex == 3 && name.Equals( "TEXCOORD", StringComparison.OrdinalIgnoreCase ) )
			{
				if ( (rwMask & 8) != 0 )
					profile.PixelReadsVertexAlpha = true;
				if ( rwMask == 8 )
					profile.PixelReadsVertexAlphaOnly = true;
				else if ( (rwMask & 7) != 0 )
					profile.PixelReadsVertexRgb = true;
			}
		}
	}

	private static string ReadAscii( ReadOnlySpan<byte> data, int offset )
	{
		if ( offset < 0 || offset >= data.Length )
			return "";
		var slice = data[offset..];
		var end = slice.IndexOf( (byte)0 );
		if ( end < 0 ) end = Math.Min( slice.Length, 128 );
		return Encoding.ASCII.GetString( slice[..end] );
	}
}
