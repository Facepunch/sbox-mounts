using System;
using System.Collections.Generic;
using System.IO;
using TheSims4.Dbpf;

namespace TheSims4.Resources;

public sealed class MatParam
{
	public required uint TypeCode { get; init; }
	public float[] Floats { get; init; } = Array.Empty<float>();
	public int[] Ints { get; init; } = Array.Empty<int>();
	public TgiKey? Texture { get; init; }
}

public sealed class MatdInfo
{
	public required uint ShaderHash { get; init; }
	public string ShaderName => ShaderNames.NameOf( ShaderHash );
	public Dictionary<uint, MatParam> Params { get; } = new();

	public float[]? FloatParam( string name ) => Params.TryGetValue( Fnv.Hash32( name ), out var p ) ? p.Floats : null;
	public TgiKey? TextureParam( string name ) => Params.TryGetValue( Fnv.Hash32( name ), out var p ) ? p.Texture : null;
	public float? FirstFloat( string name )
	{
		var f = FloatParam( name );
		return f is { Length: > 0 } ? f[0] : null;
	}
}

public sealed class MatsEntry
{
	public required uint MaterialRef { get; init; }
	public required uint StateId { get; init; }
	public required uint VariantId { get; init; }
	public TgiKey? MaterialKey { get; set; }
	public MatdInfo? Definition { get; set; }
	public MatsInfo? NestedSet { get; set; }
}

public sealed class MatsInfo
{
	public required uint NameHash { get; init; }
	public required uint DefaultRef { get; init; }
	public List<MatsEntry> Entries { get; } = new();
}

public sealed class ResolvedMaterialObject
{
	public TgiKey? Key { get; init; }
	public MatdInfo? Definition { get; init; }
	public MatsInfo? Set { get; init; }
	/// <summary>First MATD reachable (direct, or first MATD entry of a set) — python get_material_definition.</summary>
	public MatdInfo? FirstDefinition()
	{
		if ( Definition != null ) return Definition;
		if ( Set != null )
			foreach ( var e in Set.Entries )
			{
				if ( e.Definition != null ) return e.Definition;
				if ( e.NestedSet != null )
					foreach ( var ne in e.NestedSet.Entries )
						if ( ne.Definition != null ) return ne.Definition;
			}
		return null;
	}
}

public static class MaterialParser
{
	public const uint TypeMatd = 0x01D0E75Du;
	public const uint TypeMats = 0x02019972u;

	/// <summary>Resolve an RCOL block ref (embedded chunk or delayed external TGI) to MATD/MATS.</summary>
	public static ResolvedMaterialObject Resolve( RcolContainer container, uint blockRef, Func<TgiKey, byte[]?> resolveDelayed, int depth = 0 )
	{
		var key = container.ResolveRefKey( blockRef );
		if ( blockRef == 0 || depth > 4 ) return new ResolvedMaterialObject { Key = key };
		if ( container.TryGetChunkData( blockRef, out var chunk ) )
			return ParseChunk( chunk, container, key, resolveDelayed, depth );
		if ( key is { } tgi )
		{
			var payload = resolveDelayed( tgi );
			if ( payload == null ) return new ResolvedMaterialObject { Key = key };
			var sub = RcolContainer.Parse( payload );
			return ParseChunk( sub.RootData, sub, key, resolveDelayed, depth );
		}
		return new ResolvedMaterialObject { Key = key };
	}

	static ResolvedMaterialObject ParseChunk( byte[] chunk, RcolContainer container, TgiKey? key, Func<TgiKey, byte[]?> resolveDelayed, int depth )
	{
		string tag = container.TagOf( chunk );
		return tag switch
		{
			"MATD" => new ResolvedMaterialObject { Key = key, Definition = ParseMatd( chunk, container ) },
			"MTST" => new ResolvedMaterialObject { Key = key, Set = ParseMats( chunk, container, resolveDelayed, depth ) },
			_ => new ResolvedMaterialObject { Key = key },
		};
	}

	public static MatdInfo ParseMatd( byte[] chunk, RcolContainer container )
	{
		using var r = new BinaryReader( new MemoryStream( chunk ) );
		ModlInfo.ReadTag( r, "MATD" );
		uint version = r.ReadUInt32();
		r.ReadUInt32(); // material name hash
		uint shaderHash = r.ReadUInt32();
		uint dataLen = r.ReadUInt32();
		if ( version >= 0x103 ) { r.ReadUInt32(); r.ReadUInt32(); } // video/painting surface flags
		var info = new MatdInfo { ShaderHash = shaderHash };
		long blockStart = r.BaseStream.Position;
		if ( blockStart + dataLen > chunk.Length )
			throw new InvalidDataException( "MATD material block out of range" );
		ParseMaterialBlock( r, container, Math.Min( dataLen, (uint)( chunk.Length - blockStart ) ), info );
		return info;
	}

	static void ParseMaterialBlock( BinaryReader r, RcolContainer container, uint dataLen, MatdInfo info )
	{
		string tag = System.Text.Encoding.ASCII.GetString( r.ReadBytes( 4 ) );
		bool hasTextures = tag == "MTNF";
		if ( tag != "MTNF" && tag != "MTRL" ) { r.BaseStream.Seek( dataLen - 4, SeekOrigin.Current ); return; }
		r.ReadUInt32(); // zero
		r.ReadUInt32(); // param_len
		int cParams = r.ReadInt32();
		if ( cParams < 0 || cParams > 4096 ) throw new InvalidDataException( $"MATD param count {cParams} implausible" );
		var table = new List<(uint Name, uint Type, uint Size32)>( cParams );
		for ( int i = 0; i < cParams; i++ )
		{
			uint name = r.ReadUInt32();
			uint type = r.ReadUInt32();
			uint size32 = r.ReadUInt32();
			r.ReadUInt32(); // pointer
			table.Add( ( name, type, size32 ) );
		}
		foreach ( var (name, type, size32) in table )
		{
			var param = ReadParamValue( r, container, hasTextures, type, size32 );
			if ( param != null ) info.Params[name] = param;
		}
	}

	static MatParam? ReadParamValue( BinaryReader r, RcolContainer container, bool hasTextures, uint type, uint size32 )
	{
		switch ( type )
		{
			case 0x00000001: // FLOAT
				var floats = new float[size32];
				for ( uint i = 0; i < size32; i++ ) floats[i] = r.ReadSingle();
				return new MatParam { TypeCode = type, Floats = floats };
			case 0x00000002: // INT
				var ints = new int[size32];
				for ( uint i = 0; i < size32; i++ ) ints[i] = r.ReadInt32();
				return new MatParam { TypeCode = type, Ints = ints };
			case 0x00000004: case 0x00010004: case 0x00040004: // TEXTURE / IMAGE / IMAGE2
				TgiKey? tex = null;
				if ( hasTextures && size32 == 4 )
				{
					uint refId = r.ReadUInt32();
					tex = container.ResolveRefKey( refId );
					r.ReadBytes( 12 );
				}
				else if ( hasTextures && size32 == 5 )
				{
					tex = ReadTgiItg( r );
					r.ReadBytes( 4 );
				}
				else if ( !hasTextures )
				{
					tex = ReadTgiItg( r );
				}
				else
				{
					r.ReadBytes( (int)size32 * 4 );
				}
				return new MatParam { TypeCode = type, Texture = tex };
			default: // MATRIX and unknown: opaque skip of size32 u32s
				r.ReadBytes( (int)size32 * 4 );
				return new MatParam { TypeCode = type };
		}
	}

	// ITG order: instance u64, type u32, group u32.
	static TgiKey ReadTgiItg( BinaryReader r )
	{
		ulong instance = r.ReadUInt64();
		uint type = r.ReadUInt32();
		uint group = r.ReadUInt32();
		return new TgiKey( type, group, instance );
	}

	public static MatsInfo ParseMats( byte[] chunk, RcolContainer container, Func<TgiKey, byte[]?> resolveDelayed, int depth = 0 )
	{
		using var r = new BinaryReader( new MemoryStream( chunk ) );
		ModlInfo.ReadTag( r, "MTST" );
		r.ReadUInt32(); // version
		uint nameHash = r.ReadUInt32();
		uint defaultRef = r.ReadUInt32();
		uint count = r.ReadUInt32();
		if ( count > 65536 ) throw new InvalidDataException( $"MATS entry count {count} implausible" );
		var info = new MatsInfo { NameHash = nameHash, DefaultRef = defaultRef };
		for ( uint i = 0; i < count; i++ )
		{
			uint matRef = r.ReadUInt32();
			uint stateId = r.ReadUInt32();
			uint variantId = r.ReadUInt32();
			var resolved = Resolve( container, matRef, resolveDelayed, depth + 1 );
			info.Entries.Add( new MatsEntry
			{
				MaterialRef = matRef,
				StateId = stateId,
				VariantId = variantId,
				MaterialKey = resolved.Key,
				Definition = resolved.Definition,
				NestedSet = resolved.Set,
			} );
		}
		return info;
	}
}
