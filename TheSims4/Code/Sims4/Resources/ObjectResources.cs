using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TheSims4.Dbpf;

namespace TheSims4.Resources;

/// <summary>Resource type ids (from decompiled .Type fields / python ID constants).</summary>
public static class ResourceTypes
{
	public const uint Modl = 0x01661233u;
	public const uint Mlod = MlodParser.Type;
	public const uint Mats = MaterialParser.TypeMats;
	public const uint Matd = MaterialParser.TypeMatd;
	public const uint Objd = 0xC0DB5AE7u;
	public const uint Objc = 0x319E4F1Du;
	public const uint Stbl = 0x220557DAu;
	public const uint DdsImage = 3066607264u; // 0xB6C8B6A0
	public const uint DstImage = 11720834u; // 0x00B2D882
	public const uint PngImage = 0x2F7D0004u;
	public const uint LrleImage = 0x2BC04EDFu;
	public const uint Rle2Image = 0x3453CF95u;
	public const uint RlesImage = 0xBA856C78u;
	public const uint TgaImage = 796721158u;
	public const uint QueryableWorldMask = 0x0119B36Du;
	public const uint TerrainHeightMap = 0x2AD195F2u;
}

/// <summary>OBJD (0xC0DB5AE7): u16 version, u32 tableOffset(abs), at table: u16 count then
/// (u32 typedId, i32 offsetAbs) entries; value bytes lie between successive offsets.
/// Typed id = FNV32(propertyName) XOR FNV32(typeName); resource-key arrays use XOR constant
/// 2759085042 from the decompiled reader. string8 = i32 length + ASCII; keys = i32 byteCount
/// then per key (instanceHi u32, instanceLo u32, type u32, group u32).</summary>
public sealed class ObjdInfo
{
	public string MaterialVariant { get; private set; } = "";
	public string Name { get; private set; } = "";
	public List<TgiKey> ModelKeys { get; private set; } = new();

	const uint KArray = 2759085042u;
	readonly Dictionary<uint, byte[]> props = new();

	public static ObjdInfo Parse( byte[] payload )
	{
		var info = new ObjdInfo();
		if ( payload.Length < 6 ) throw new InvalidDataException( "OBJD too short" );
		using var r = new BinaryReader( new MemoryStream( payload ) );
		r.ReadUInt16(); // version
		uint tableAbs = r.ReadUInt32();
		if ( tableAbs < 6 || tableAbs + 2 > payload.Length ) throw new InvalidDataException( "OBJD table offset out of range" );
		r.BaseStream.Seek( tableAbs, SeekOrigin.Begin );
		ushort count = r.ReadUInt16();
		var entries = new List<(uint Id, int Rel)>( count );
		for ( int i = 0; i < count; i++ )
		{
			uint id = r.ReadUInt32();
			int rel = r.ReadInt32() - 6;
			entries.Add( ( id, rel ) );
		}
		int dataLen = (int)tableAbs - 6;
		for ( int i = 0; i < entries.Count; i++ )
		{
			int start = entries[i].Rel;
			int end = i + 1 < entries.Count ? entries[i + 1].Rel : dataLen;
			if ( start < 0 || end < start || end > dataLen ) continue;
			var data = new byte[end - start];
			Array.Copy( payload, 6 + start, data, 0, data.Length );
			info.props[entries[i].Id] = data;
		}
		info.MaterialVariant = info.GetString8( "MaterialVariant" ) ?? "";
		info.Name = info.GetString8( "Name" ) ?? "";
		info.ModelKeys = info.GetKeys( "Model" );
		return info;
	}

	byte[]? Prop( string name, uint typeHash )
	{
		uint id = Fnv.Hash32( name ) ^ typeHash;
		return props.TryGetValue( id, out var d ) ? d : null;
	}

	public string? GetString8( string name )
	{
		var data = Prop( name, Fnv.Hash32( "string8" ) );
		if ( data == null || data.Length < 4 ) return null;
		int len = BitConverter.ToInt32( data, 0 );
		if ( len < 0 || 4 + len > data.Length ) return null;
		return Encoding.ASCII.GetString( data, 4, len );
	}

	public List<TgiKey> GetKeys( string name )
	{
		var list = new List<TgiKey>();
		var data = Prop( name, KArray );
		if ( data == null || data.Length < 4 ) return list;
		int byteCount = BitConverter.ToInt32( data, 0 );
		int count = byteCount / 4;
		for ( int i = 0; i < count; i++ )
		{
			int o = 4 + i * 16;
			if ( o + 16 > data.Length ) break;
			uint hi = BitConverter.ToUInt32( data, o );
			uint lo = BitConverter.ToUInt32( data, o + 4 );
			uint type = BitConverter.ToUInt32( data, o + 8 );
			uint group = BitConverter.ToUInt32( data, o + 12 );
			list.Add( new TgiKey( type, group, ( (ulong)hi << 32 ) | lo ) );
		}
		return list;
	}
}

public sealed class ObjcInfo
{
	public uint NameHash { get; init; }
	public ushort SortField { get; init; } // CTProduct SwatchColorsSortPriority
	public ulong PrototypeId { get; init; }
	public uint Version { get; init; }
	public System.Collections.Generic.List<uint> Tags { get; init; } = new();
	/// OBJC v25+ fallback object key (usually an OBJD) used when this entry's model does not resolve (e.g. -bm build-mode variants).
	public TgiKey? FallbackObject { get; init; }
}

/// <summary>OBJC (0x319E4F1D) partial parse, field order per decompiled /// ObjectCatalogResource.Read + CTProduct.Read + AuralProperties.Read. Stops after PrototypeId.</summary>
public static class ObjcParser
{
	public static ObjcInfo Parse( byte[] payload )
	{
		using var r = new BinaryReader( new MemoryStream( payload ) );
		uint version = r.ReadUInt32();
		// CTProduct
		uint ctVersion = r.ReadUInt32();
		uint nameHash = r.ReadUInt32();
		r.ReadUInt32(); // DescriptionHash
		r.ReadInt32(); // price
		r.ReadUInt64(); // thumbnail hash
		r.ReadUInt32(); // dev category flags
		byte styleCount = r.ReadByte();
		r.ReadBytes( styleCount * 16 );
		if ( ctVersion >= 10 )
		{
			r.ReadInt16();
			r.ReadByte();
			r.ReadBytes( 9 );
		}
		else
		{
			byte unused = r.ReadByte();
			if ( unused > 0 ) r.ReadByte();
		}
		int tagCount = r.ReadInt32();
		var tags = new System.Collections.Generic.List<uint>();
		for ( int ti = 0; ti < tagCount; ti++ )
			tags.Add( ctVersion < 10 ? r.ReadUInt16() : r.ReadUInt32() );
		uint tooltipCount = r.ReadUInt32();
		r.ReadBytes( (int)tooltipCount * 6 ); // u16 tag + i32 value
		r.ReadUInt32(); r.ReadUInt32(); // gameplay description keys
		ushort sortPriority = r.ReadUInt16();
		r.ReadUInt64(); // variant thumb image hash
		// AuralMaterials: u32 version + 3 x u32
		r.ReadUInt32(); r.ReadUInt32(); r.ReadUInt32(); r.ReadUInt32();
		// AuralProperties rest
		uint auralVersion = r.ReadUInt32();
		r.ReadUInt32(); // quality
		if ( auralVersion > 1 ) r.ReadUInt32();
		if ( auralVersion == 3 ) { r.ReadUInt64(); r.ReadByte(); }
		if ( auralVersion > 3 )
		{
			byte u1Count = r.ReadByte();
			r.ReadBytes( u1Count * 4 );
		}
		if ( auralVersion > 4 ) r.ReadByte();
		// ObjectCatalogResource tail up to PrototypeId
		r.ReadUInt32(); // Unused1
		r.ReadUInt32(); // Unused2 (function flags)
		r.ReadUInt32(); // Unused3
		r.ReadUInt32(); // PlacementFlagsHigh
		r.ReadUInt32(); // PlacementFlagsLow
		r.ReadUInt64(); // SlotTypeSet
		r.ReadByte(); // slot deco size
		ulong prototypeId = r.ReadUInt64();
		r.ReadByte(); // StateUsage
		byte swatchColorCount = r.ReadByte();
		r.ReadBytes( swatchColorCount * 4 ); // swatch colors (BGRA bytes)
		r.ReadUInt32(); // FenceHeight
		r.ReadByte(); // IsStackable
		r.ReadByte(); // CanItemDepreciate
		TgiKey? fallback = null;
		if ( version >= 25 )
		{
			ulong fbInstance = r.ReadUInt64();
			uint fbType = r.ReadUInt32();
			uint fbGroup = r.ReadUInt32();
			if ( fbInstance != 0 ) fallback = new TgiKey( fbType, fbGroup, fbInstance );
		}
		return new ObjcInfo { NameHash = nameHash, SortField = sortPriority, PrototypeId = prototypeId, Version = version, Tags = tags, FallbackObject = fallback };
	}
}

/// <summary>STBL (0x220557DA): "STBL", u16 version, u8 compressed, u64 count, 2 reserved,
/// u32 total length, then entries (u32 key, u8 flags, u16 byteLength, UTF-8 bytes).</summary>
public static class StblParser
{
	public static List<(uint Key, string Value)> ParseEntries( byte[] payload )
	{
		var list = new List<(uint, string)>();
		if ( payload.Length < 21 ) return list;
		using var r = new BinaryReader( new MemoryStream( payload ) );
		string tag = Encoding.ASCII.GetString( r.ReadBytes( 4 ) );
		if ( tag != "STBL" ) return list;
		r.ReadUInt16();
		r.ReadByte();
		ulong count = r.ReadUInt64();
		r.ReadBytes( 2 );
		r.ReadUInt32();
		for ( ulong i = 0; i < count; i++ )
		{
			if ( r.BaseStream.Position + 7 > payload.Length ) break;
			uint key = r.ReadUInt32();
			r.ReadByte(); // flags
			ushort len = r.ReadUInt16();
			if ( r.BaseStream.Position + len > payload.Length ) break;
			string value = Encoding.UTF8.GetString( r.ReadBytes( len ) );
			list.Add( ( key, value ) );
		}
		return list;
	}
}
