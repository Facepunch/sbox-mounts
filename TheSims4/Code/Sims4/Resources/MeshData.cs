using System;
using System.Collections.Generic;
using System.IO;
using TheSims4.Dbpf;

namespace TheSims4.Resources;

public readonly record struct SimVector4( float X, float Y, float Z, float W );
public readonly record struct SimVector2( float X, float Y );

public sealed class MeshState
{
	public required uint StateHash { get; init; }
	public required int StartIndex { get; init; }
	public required int MinVertexIndex { get; init; }
	public required int VertexCount { get; init; }
	public required int PrimitiveCount { get; init; }
}

/// <summary>Whole-mesh decoded geometry in raw Sims coordinates (pre-transform; see Geometry.cs).</summary>
public sealed class DecodedMesh
{
	public uint ShaderHash { get; set; }
	public string ShaderName => ShaderNames.NameOf( ShaderHash );
	public TgiKey? MaterialKey { get; set; }
	public MatdInfo? MaterialDefinition { get; set; }
	public MatsInfo? MaterialSet { get; set; }
	public SimVector3[] Positions { get; set; } = Array.Empty<SimVector3>();
	public SimVector3[] Normals { get; set; } = Array.Empty<SimVector3>();
	public SimVector4[] Tangents { get; set; } = Array.Empty<SimVector4>();
	public SimVector2[] Uv1 { get; set; } = Array.Empty<SimVector2>();
	public SimVector2[] Uv2 { get; set; } = Array.Empty<SimVector2>();
	public byte[] Colors { get; set; } = Array.Empty<byte>(); // RGBA per vertex, empty if none
	public int[] Indices { get; set; } = Array.Empty<int>(); // whole-mesh slice, values as stored
	public int[] AllIndices { get; set; } = Array.Empty<int>(); // full per-mesh IBUF (main range followed by material-state ranges)
	public List<MeshState> States { get; } = new();
	public SimBounds Bounds { get; set; }
	public uint Flags { get; set; }
	
	public string? UnsupportedReason { get; set; }
	public int StartIndex { get; set; }
	public bool IsShadow => ShaderHash == ShaderNames.DropshadowHash || ShaderHash == ShaderNames.ShadowmapHash;
}

public sealed class VertexDecl
{
	public required uint Usage { get; init; }
	public required uint UsageIndex { get; init; }
	public required uint Format { get; init; }
	public required uint Offset { get; init; }
}

public sealed class VertexFormatInfo
{
	public required int Stride { get; init; }
	public required List<VertexDecl> Declarations { get; init; }

	public const uint UsagePosition = 0, UsageNormal = 1, UsageUv = 2, UsageBlendIndex = 3, UsageBlendWeight = 4, UsageTangent = 5, UsageColor = 6;

	public static VertexFormatInfo Parse( byte[] chunk )
	{
		using var r = new BinaryReader( new MemoryStream( chunk ) );
		ModlInfo.ReadTag( r, "VRTF" );
		r.ReadUInt32(); // version
		int stride = r.ReadInt32();
		int count = r.ReadInt32();
		uint extended = r.ReadUInt32();
		var decls = new List<VertexDecl>( Math.Max( count, 0 ) );
		for ( int i = 0; i < count; i++ )
		{
			VertexDecl d = extended > 0
				? new VertexDecl { Usage = r.ReadUInt32(), UsageIndex = r.ReadUInt32(), Format = r.ReadUInt32(), Offset = r.ReadUInt32() }
				: new VertexDecl { Usage = r.ReadByte(), UsageIndex = r.ReadByte(), Format = r.ReadByte(), Offset = r.ReadByte() };
			decls.Add( d );
		}
		return new VertexFormatInfo { Stride = stride, Declarations = decls };
	}

	// Fallbacks when the VRTF ref is null (geometry.py get_vertex_format).
	public static VertexFormatInfo DefaultSunShadow() => new()
	{
		Stride = 8,
		Declarations = new() { new VertexDecl { Usage = 0, UsageIndex = 0, Format = 7, Offset = 0 } },
	};
	public static VertexFormatInfo DefaultDropShadow() => new()
	{
		Stride = 16,
		Declarations = new()
		{
			new VertexDecl { Usage = 0, UsageIndex = 0, Format = 12, Offset = 0 },
			new VertexDecl { Usage = 2, UsageIndex = 0, Format = 7, Offset = 8 },
		},
	};
}

/// <summary>MLOD parser: tag, u32 version, i32 meshCount, then ObjectMesh records.
/// Vertex decode ported from buybuild/geometry.py read_element branch order; positions via the
/// per-vertex u16 scalar (SHORT4: 0x3FFF fallback, USHORT4N: 511), UVs via material uvscales.</summary>
public static class MlodParser
{
	public const uint Type = 0x01D10F34u;

	public static List<DecodedMesh> Parse( byte[] mlodChunk, RcolContainer container, Func<TgiKey, byte[]?> resolveDelayed, bool decodeGeometry = true )
	{
		using var r = new BinaryReader( new MemoryStream( mlodChunk ) );
		ModlInfo.ReadTag( r, "MLOD" );
		uint version = r.ReadUInt32();
		int meshCount = r.ReadInt32();
		var meshes = new List<DecodedMesh>( Math.Max( meshCount, 0 ) );
		for ( int i = 0; i < meshCount; i++ )
			meshes.Add( ParseMesh( r, version, container, resolveDelayed, decodeGeometry ) );
		return meshes;
	}

	static DecodedMesh ParseMesh( BinaryReader r, uint parentVersion, RcolContainer container, Func<TgiKey, byte[]?> resolveDelayed, bool decodeGeometry )
	{
		uint dataLen = r.ReadUInt32();
		long end = r.BaseStream.Position + dataLen;
		r.ReadUInt32(); // name hash
		uint materialRef = r.ReadUInt32();
		uint vrtfRef = r.ReadUInt32();
		uint vbufRef = r.ReadUInt32();
		uint ibufRef = r.ReadUInt32();
		uint flagsPacked = r.ReadUInt32();
		uint primitiveType = flagsPacked & 0xFF;
		uint flags = flagsPacked >> 8;
		uint streamOffset = r.ReadUInt32();
		r.ReadInt32(); // start_vertex (unused on read)
		int startIndex = r.ReadInt32();
		r.ReadInt32(); // mesh min_vertex_index (ignored for whole-mesh reads)
		int vertexCount = r.ReadInt32();
		int primitiveCount = r.ReadInt32();
		var bounds = SimBounds.FromReader( r );
		uint skinRef = r.ReadUInt32();
		int boneCount = r.ReadInt32();
		for ( int i = 0; i < boneCount; i++ ) r.ReadUInt32();
		uint scaleOffsetsRef = r.ReadUInt32();
		int stateCount = r.ReadInt32();
		var states = new List<MeshState>( Math.Max( stateCount, 0 ) );
		for ( int i = 0; i < stateCount; i++ )
		{
			states.Add( new MeshState
			{
				StateHash = r.ReadUInt32(),
				StartIndex = r.ReadInt32(),
				MinVertexIndex = r.ReadInt32(),
				VertexCount = r.ReadInt32(),
				PrimitiveCount = r.ReadInt32(),
			} );
		}
		if ( parentVersion > 0x201 )
		{
			r.ReadUInt32(); // parent_name
			r.ReadSingle(); r.ReadSingle(); r.ReadSingle(); // mirror_plane_normal
			r.ReadSingle(); // mirror_plane_offset
		}
		r.ReadUInt32(); // unknown
		if ( parentVersion >= 0x206 && r.BaseStream.Position < end )
		{
			long remaining = end - r.BaseStream.Position;
			int extraBounds = (int)( remaining / 24 );
			for ( int i = 0; i < extraBounds; i++ ) SimBounds.FromReader( r );
		}
		r.BaseStream.Seek( end, SeekOrigin.Begin );

		var mesh = new DecodedMesh { Bounds = bounds, Flags = flags };
		mesh.StartIndex = startIndex;
		foreach ( var s in states ) mesh.States.Add( s );
		_ = skinRef;

		var material = MaterialParser.Resolve( container, materialRef, resolveDelayed );
		mesh.MaterialKey = material.Key;
		mesh.MaterialDefinition = material.Definition;
		mesh.MaterialSet = material.Set;
		var firstDef = material.FirstDefinition();
		mesh.ShaderHash = firstDef?.ShaderHash ?? 0;

		if ( !decodeGeometry )
		{
			mesh.Indices = Array.Empty<int>();
			return mesh;
		}
		if ( primitiveType != 3 )
		{
			mesh.UnsupportedReason = $"primitive type {primitiveType} (only TRIANGLE_LIST=3 supported)";
			return mesh;
		}
		if ( vertexCount < 0 || primitiveCount < 0 || vertexCount > 10_000_000 || primitiveCount > 10_000_000 )
		{
			mesh.UnsupportedReason = $"implausible counts verts={vertexCount} prims={primitiveCount}";
			return mesh;
		}

		VertexFormatInfo format;
		if ( vrtfRef == 0 )
		{
			format = ( flags & 0x10 ) != 0 ? VertexFormatInfo.DefaultSunShadow() : VertexFormatInfo.DefaultDropShadow();
		}
		else
		{
			var vfChunk = GetChunkBytes( container, vrtfRef, resolveDelayed );
			if ( vfChunk == null ) { mesh.UnsupportedReason = "missing VRTF chunk"; return mesh; }
			format = VertexFormatInfo.Parse( vfChunk );
		}

		var vbuf = GetChunkBytes( container, vbufRef, resolveDelayed );
		var ibuf = GetChunkBytes( container, ibufRef, resolveDelayed );
		if ( vbuf == null || ibuf == null ) { mesh.UnsupportedReason = "missing VBUF/IBUF chunk"; return mesh; }

		float[] uvScales = firstDef?.FloatParam( "uvscales" ) is { Length: >= 1 } uvs
			? Pad( uvs, 4, 1f / 0x7FFF )
			: new[] { 1f / 0x7FFF, 1f / 0x7FFF, 1f / 0x7FFF, 1f / 0x7FFF };
		_ = scaleOffsetsRef;

		var vdata = ParseVbufPayload( vbuf );
		DecodeVertices( mesh, vdata, format, streamOffset, vertexCount, uvScales );

		var allIndices = ParseIbuf( ibuf );
		long start = startIndex;
		long count = (long)primitiveCount * 3;
		if ( start < 0 || start + count > allIndices.Length )
		{
			mesh.UnsupportedReason = $"index slice out of range start={startIndex} count={count} of {allIndices.Length}";
			mesh.Indices = Array.Empty<int>();
			return mesh;
		}
		mesh.AllIndices = allIndices;
		var slice = new int[count];
		Array.Copy( allIndices, start, slice, 0, count );
		mesh.Indices = slice;
		return mesh;
	}

	static float[] Pad( float[] src, int len, float fill )
	{
		if ( src.Length >= len ) return src;
		var dst = new float[len];
		Array.Copy( src, dst, src.Length );
		for ( int i = src.Length; i < len; i++ ) dst[i] = fill;
		return dst;
	}

	static byte[]? GetChunkBytes( RcolContainer container, uint blockRef, Func<TgiKey, byte[]?> resolveDelayed )
	{
		if ( container.TryGetChunkData( blockRef, out var data ) ) return data;
		var key = container.ResolveRefKey( blockRef );
		if ( key is { } tgi )
		{
			var payload = resolveDelayed( tgi );
			if ( payload == null ) return null;
			// Standalone VRTF/VBUF/IBUF resources are RCOL containers; embedded chunks are raw.
			try { return RcolContainer.Parse( payload ).RootData; }
			catch ( InvalidDataException ) { return payload; }
		}
		return null;
	}

	static byte[] ParseVbufPayload( byte[] chunk )
	{
		using var r = new BinaryReader( new MemoryStream( chunk ) );
		ModlInfo.ReadTag( r, "VBUF" );
		r.ReadUInt32(); // version
		r.ReadUInt32(); // must be 0
		r.ReadUInt32(); // swizzleInfoRef (parsed by reference reader, unused on read)
		return r.ReadBytes( (int)( chunk.Length - r.BaseStream.Position ) );
	}

	static int[] ParseIbuf( byte[] chunk )
	{
		using var r = new BinaryReader( new MemoryStream( chunk ) );
		ModlInfo.ReadTag( r, "IBUF" );
		r.ReadUInt32(); // version
		uint flags = r.ReadUInt32();
		r.ReadUInt32(); // unknown
		bool is32 = ( flags & 0x2 ) != 0;
		bool differenced = ( flags & 0x1 ) != 0;
		int count = is32 ? ( chunk.Length - (int)r.BaseStream.Position ) / 4 : ( chunk.Length - (int)r.BaseStream.Position ) / 2;
		var indices = new int[count];
		long last = 0;
		for ( int i = 0; i < count; i++ )
		{
			long v = is32 ? r.ReadInt32() : r.ReadInt16();
			if ( differenced ) { last += v; indices[i] = unchecked( (int)last ); }
			else indices[i] = unchecked( (int)v );
		}
		return indices;
	}

	static int FloatCount( uint format ) => format switch
	{
		0 => 1,
		1 or 6 or 11 => 2,
		2 or 7 or 8 or 10 or 12 => 3,
		3 or 4 or 5 => 4,
		_ => throw new InvalidDataException( $"Unhandled vertex format {format}" ),
	};

	static void DecodeVertices( DecodedMesh mesh, byte[] vdata, VertexFormatInfo format, uint streamOffset, int vertexCount, float[] uvScales )
	{
		var positions = new SimVector3[vertexCount];
		var normals = new SimVector3[vertexCount];
		var tangents = new SimVector4[vertexCount];
		var uvLayers = new List<SimVector2[]>();
		byte[] colors = null;
		var buf = new float[4];
		using var r = new BinaryReader( new MemoryStream( vdata ) );
		for ( int v = 0; v < vertexCount; v++ )
		{
			long vertexStart = (long)streamOffset + (long)v * format.Stride;
			foreach ( var decl in format.Declarations )
			{
				r.BaseStream.Seek( vertexStart + decl.Offset, SeekOrigin.Begin );
				ReadElement( r, decl, uvScales, buf );
				switch ( decl.Usage )
				{
					case VertexFormatInfo.UsagePosition:
						positions[v] = new SimVector3( buf[0], buf[1], buf[2] );
						break;
					case VertexFormatInfo.UsageNormal:
						normals[v] = new SimVector3( buf[0], buf[1], buf[2] );
						break;
					case VertexFormatInfo.UsageTangent:
						tangents[v] = new SimVector4( buf[0], buf[1], buf[2], buf[3] );
						break;
					case VertexFormatInfo.UsageColor:
						colors ??= new byte[vertexCount * 4];
						for ( int c = 0; c < 4; c++ ) colors[v * 4 + c] = (byte)Math.Clamp( MathF.Round( buf[c] * 255f ), 0, 255 );
						break;
					case VertexFormatInfo.UsageUv:
						while ( uvLayers.Count <= decl.UsageIndex ) uvLayers.Add( new SimVector2[vertexCount] );
						uvLayers[(int)decl.UsageIndex][v] = new SimVector2( buf[0], buf[1] );
						break;
					default:
						break; // blend index/weight: static props
				}
			}
		}
		mesh.Positions = positions;
		mesh.Normals = normals;
		mesh.Tangents = tangents;
		mesh.Colors = colors ?? Array.Empty<byte>();
		mesh.Uv1 = uvLayers.Count > 0 ? uvLayers[0] : Array.Empty<SimVector2>();
		mesh.Uv2 = uvLayers.Count > 1 ? uvLayers[1] : Array.Empty<SimVector2>();
	}

	static void ReadElement( BinaryReader r, VertexDecl decl, float[] uvScales, float[] buf )
	{
		buf[0] = buf[1] = buf[2] = buf[3] = 0f;
		uint fmt = decl.Format;
		// 1. FLOAT family (any usage)
		if ( fmt <= 3 )
		{
			int n = FloatCount( fmt );
			for ( int i = 0; i < n; i++ ) buf[i] = r.ReadSingle();
			return;
		}
		// 2. UV formats
		if ( decl.Usage == VertexFormatInfo.UsageUv )
		{
			float scale = uvScales[Math.Min( (int)decl.UsageIndex, uvScales.Length - 1 )];
			if ( fmt == 6 ) // SHORT2
			{
				buf[0] = r.ReadInt16() * scale;
				buf[1] = r.ReadInt16() * scale;
				return;
			}
			if ( fmt == 7 ) // SHORT4: [s0,s1,s3] (s2 asserted 0 by reference reader)
			{
				short s0 = r.ReadInt16(), s1 = r.ReadInt16();
				r.ReadInt16();
				short s3 = r.ReadInt16();
				buf[0] = s0 * scale; buf[1] = s1 * scale; buf[2] = s3 * scale;
				return;
			}
			throw new InvalidDataException( $"Unhandled UV vertex format {fmt}" );
		}
		// 3. BLEND_WEIGHT / COLOR: 4x u8 normalized
		if ( decl.Usage == VertexFormatInfo.UsageBlendWeight || decl.Usage == VertexFormatInfo.UsageColor )
		{
			for ( int i = 0; i < 4; i++ ) buf[i] = r.ReadByte() / 255f;
			return;
		}
		// 4. UBYTE4: 4x signed byte raw (blend indices)
		if ( fmt == 4 )
		{
			for ( int i = 0; i < 4; i++ ) buf[i] = r.ReadSByte();
			return;
		}
		// 5. UBYTE4N (NORMAL/TANGENT only): biased signed decode
		if ( fmt == 8 )
		{
			if ( decl.Usage != VertexFormatInfo.UsageNormal && decl.Usage != VertexFormatInfo.UsageTangent )
				throw new InvalidDataException( "UBYTE4N only valid for NORMAL/TANGENT" );
			for ( int i = 0; i < 4; i++ )
			{
				int b = r.ReadSByte();
				buf[i] = b > 0 ? ( b - 0x80 ) / 127f : ( b + 0x80 ) / 127f;
			}
			return;
		}
		// 6. SHORT2 (non-UV)
		if ( fmt == 6 )
		{
			buf[0] = r.ReadInt16() / 65535f;
			buf[1] = r.ReadInt16() / 65535f;
			return;
		}
		// 7. SHORT4: 3x i16 / per-vertex u16 scalar (0 -> 0x3FFF)
		if ( fmt == 7 )
		{
			short s0 = r.ReadInt16(), s1 = r.ReadInt16(), s2 = r.ReadInt16();
			ushort scalar = r.ReadUInt16();
			if ( scalar == 0 ) scalar = 0x3FFF;
			buf[0] = s0 / (float)scalar; buf[1] = s1 / (float)scalar; buf[2] = s2 / (float)scalar;
			return;
		}
		// 8. USHORT4N: 3x i16 / per-vertex u16 scalar (0 -> 511)
		if ( fmt == 12 )
		{
			short s0 = r.ReadInt16(), s1 = r.ReadInt16(), s2 = r.ReadInt16();
			ushort scalar = r.ReadUInt16();
			if ( scalar == 0 ) scalar = 511;
			buf[0] = s0 / (float)scalar; buf[1] = s1 / (float)scalar; buf[2] = s2 / (float)scalar;
			return;
		}
		throw new InvalidDataException( $"Unhandled vertex format {fmt} for usage {decl.Usage}" );
	}
}
