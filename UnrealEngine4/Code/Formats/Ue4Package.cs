using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace UnrealEngine4.Formats;

public interface IUe4BulkSource
{
	byte[] ReadBulk( string package, long offset, int length );
}

public enum UePropertyKind
{
	Raw, Int, Float, Bool, Byte, Name, String, ObjectRef, Struct, Array
}

public sealed class UeProperty
{
	public string Name = string.Empty;
	public string Type = string.Empty;
	public int Size;
	public int ArrayIndex;
	public string StructName = string.Empty;
	public string EnumName = string.Empty;
	public string InnerType = string.Empty;
	public UePropertyKind Kind;
	public int IntValue;
	public float FloatValue;
	public bool BoolValue;
	public byte ByteValue;
	public string StringValue = string.Empty;
	public int ObjectRef;
	public byte[]? Raw;
	public UeStruct? Struct;
	public List<UeProperty>? Elements;

	public bool IsObjectRef => Kind == UePropertyKind.ObjectRef;

	public UeVector3 AsVector()
	{
		if ( Raw is { Length: >= 12 } )
			return new UeVector3( ReadFloat( Raw, 0 ), ReadFloat( Raw, 4 ), ReadFloat( Raw, 8 ) );
		return new UeVector3( FloatValue, FloatValue, FloatValue );
	}

	public UeVector2 AsVector2()
	{
		if ( Raw is { Length: >= 8 } )
			return new UeVector2( ReadFloat( Raw, 0 ), ReadFloat( Raw, 4 ) );
		return new UeVector2( FloatValue, FloatValue );
	}

	public UeRotator AsRotator()
	{
		if ( Raw is { Length: >= 12 } )
			return new UeRotator( ReadFloat( Raw, 0 ), ReadFloat( Raw, 4 ), ReadFloat( Raw, 8 ) );
		return default;
	}

	public UeVector4 AsLinearColor()
	{
		if ( Raw is { Length: >= 16 } )
			return new UeVector4( ReadFloat( Raw, 0 ), ReadFloat( Raw, 4 ), ReadFloat( Raw, 8 ), ReadFloat( Raw, 12 ) );
		return new UeVector4( 1, 1, 1, 1 );
	}

	public UeColor AsColor()
	{
		if ( Raw is { Length: >= 4 } )
			return new UeColor( Raw[2], Raw[1], Raw[0], Raw[3] ); // stored B,G,R,A
		return new UeColor( 255, 255, 255, 255 );
	}

	internal static float ReadFloat( byte[] data, int offset ) =>
		BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( offset ) );
}

public sealed class UeStruct
{
	public List<UeProperty> Properties { get; } = [];

	public UeProperty? Find( string name )
	{
		for ( var i = 0; i < Properties.Count; i++ )
			if ( string.Equals( Properties[i].Name, name, StringComparison.OrdinalIgnoreCase ) ) return Properties[i];
		return null;
	}

	public bool TryGet( string name, out UeProperty property )
	{
		var found = Find( name );
		if ( found != null ) { property = found; return true; }
		property = null!;
		return false;
	}

	public int GetInt( string name, int fallback = 0 ) => Find( name ) is { } p ? p.IntValue : fallback;
	public float GetFloat( string name, float fallback = 0 ) => Find( name ) is { } p ? p.FloatValue : fallback;
	public bool GetBool( string name, bool fallback = false ) => Find( name ) is { } p ? p.BoolValue : fallback;
	public string GetName( string name, string fallback = "" ) => Find( name ) is { } p ? p.StringValue : fallback;
	public int GetObjectRef( string name ) => Find( name )?.ObjectRef ?? 0;
}

public sealed class UeBulkDataHeader
{
	public uint Flags;
	public int ElementCount;
	public int SizeOnDisk;
	public long Offset;
}

public sealed class UeExport
{
	public int Index;
	public string ClassName = string.Empty;
	public string ObjectName = string.Empty;
	public int ClassIndex;
	public int SuperIndex;
	public int TemplateIndex;
	public int OuterIndex;
	public uint ObjectFlags;
	public long SerialSize;
	public long SerialOffset;
	public uint PackageFlags;
	public bool NotAlwaysLoaded;
	public bool IsAsset;
	public List<UeProperty>? Properties;
	public int TagEnd;
	public UeStruct? PropertyStruct;
}

public sealed class UeImport
{
	public string ClassPackage = string.Empty;
	public string ClassName = string.Empty;
	public int OuterIndex;
	public string ObjectName = string.Empty;
	public string PackagePath = string.Empty;
}

public sealed class Ue4Package
{
	public const uint PackageFileTag = 0x9E2A83C1;

	public string PackagePath { get; }
	public byte[] Uasset { get; }
	public byte[] Uexp { get; }
	public uint PackageFlags { get; }
	public int FileVersionUE4 { get; }
	public int TotalHeaderSize { get; }
	public long BulkDataStartOffset { get; }
	public string[] Names { get; }
	public List<UeExport> Exports { get; } = [];
	public List<UeImport> Imports { get; } = [];
	public IUe4BulkSource? Bulk { get; }

	public Ue4Package( byte[] uasset, byte[]? uexp, string packagePath, IUe4BulkSource? bulk = null )
	{
		Uasset = uasset ?? throw new ArgumentNullException( nameof( uasset ) );
		Uexp = uexp ?? [];
		PackagePath = packagePath;
		Bulk = bulk;
		var cursor = 0;
		var tag = ReadUInt32( uasset, ref cursor );
		if ( tag != PackageFileTag )
			throw new InvalidDataException( $"Invalid uasset tag 0x{tag:X8} in {packagePath}" );
		var legacyFileVersion = ReadInt( uasset, ref cursor );
		if ( legacyFileVersion != -7 )
			throw new InvalidDataException( $"Unsupported legacy file version {legacyFileVersion} in {packagePath}" );

		ReadInt( uasset, ref cursor ); // LegacyUE3Version
		FileVersionUE4 = ReadInt( uasset, ref cursor );
		ReadInt( uasset, ref cursor ); // FileVersionLicenseeUE4
		var customVersionCount = ReadInt( uasset, ref cursor );
		if ( customVersionCount < 0 || customVersionCount > 100000 )
			throw new InvalidDataException( $"Invalid custom version count {customVersionCount} in {packagePath}" );
		cursor += customVersionCount * 20;
		if ( cursor > uasset.Length ) throw new InvalidDataException( $"Truncated custom versions in {packagePath}" );

		TotalHeaderSize = ReadInt( uasset, ref cursor );
		ReadFString( uasset, ref cursor ); // FolderName
		PackageFlags = ReadUInt32( uasset, ref cursor );
		var nameCount = ReadInt( uasset, ref cursor );
		var nameOffset = ReadInt( uasset, ref cursor );
		ReadInt( uasset, ref cursor ); // GatherableTextDataCount
		ReadInt( uasset, ref cursor ); // GatherableTextDataOffset
		var exportCount = ReadInt( uasset, ref cursor );
		var exportOffset = ReadInt( uasset, ref cursor );
		var importCount = ReadInt( uasset, ref cursor );
		var importOffset = ReadInt( uasset, ref cursor );

		if ( nameCount < 0 || exportCount < 0 || importCount < 0 )
			throw new InvalidDataException( $"Invalid table counts in {packagePath}" );
		if ( TotalHeaderSize != uasset.Length )
			throw new InvalidDataException( $"Unexpected header size {TotalHeaderSize} (uasset {uasset.Length}) in {packagePath}" );

		// Remaining summary fields needed for external bulk payload offsets in UE4.22 cooked packages.
		ReadInt( uasset, ref cursor ); // DependsOffset
		ReadInt( uasset, ref cursor ); // SoftPackageReferencesCount
		ReadInt( uasset, ref cursor ); // SoftPackageReferencesOffset
		ReadInt( uasset, ref cursor ); // SearchableNamesOffset
		ReadInt( uasset, ref cursor ); // ThumbnailTableOffset
		cursor += 16; // PackageGuid
		if ( ( PackageFlags & 0x80000000u ) == 0 )
		{
			cursor += 16; // PersistentGuid
		}
		var generationCount = ReadInt( uasset, ref cursor );
		if ( generationCount < 0 || generationCount > 1_000_000 ) throw new InvalidDataException( $"Invalid generation count in {packagePath}" );
		cursor += generationCount * 8;
		for ( var i = 0; i < 2; i++ )
		{
			cursor += 10; // FEngineVersion major/minor/patch/changelist
			ReadFString( uasset, ref cursor ); // branch
		}
		ReadInt( uasset, ref cursor ); // CompressionFlags
		var compressedChunkCount = ReadInt( uasset, ref cursor );
		if ( compressedChunkCount != 0 ) throw new InvalidDataException( $"Compressed package chunks are unsupported in {packagePath}" );
		ReadInt( uasset, ref cursor ); // PackageSource
		var additionalPackageCount = ReadInt( uasset, ref cursor );
		if ( additionalPackageCount < 0 || additionalPackageCount > 1_000_000 ) throw new InvalidDataException( $"Invalid additional package count in {packagePath}" );
		for ( var i = 0; i < additionalPackageCount; i++ ) ReadFString( uasset, ref cursor );
		ReadInt( uasset, ref cursor ); // AssetRegistryDataOffset
		BulkDataStartOffset = ReadInt64( uasset, ref cursor );
		if ( cursor > uasset.Length ) throw new InvalidDataException( $"Truncated package summary in {packagePath}" );

		var nameCursor = nameOffset;
		Names = new string[nameCount];
		for ( var i = 0; i < nameCount; i++ )
		{
			Names[i] = ReadFString( uasset, ref nameCursor );
			nameCursor += 4; // name hashes
			if ( nameCursor > uasset.Length ) throw new InvalidDataException( $"Truncated name table in {packagePath}" );
		}

		var importCursor = importOffset;
		for ( var i = 0; i < importCount; i++ )
		{
			var import = new UeImport
			{
				ClassPackage = ReadFName( uasset, ref importCursor, Names ),
				ClassName = ReadFName( uasset, ref importCursor, Names ),
				OuterIndex = ReadInt( uasset, ref importCursor ),
				ObjectName = ReadFName( uasset, ref importCursor, Names )
			};
			Imports.Add( import );
		}

		var exportCursor = exportOffset;
		for ( var i = 0; i < exportCount; i++ )
		{
			var export = new UeExport
			{
				Index = i + 1,
				ClassIndex = ReadInt( uasset, ref exportCursor ),
				SuperIndex = ReadInt( uasset, ref exportCursor ),
				TemplateIndex = ReadInt( uasset, ref exportCursor ),
				OuterIndex = ReadInt( uasset, ref exportCursor )
			};
			export.ObjectName = ReadFName( uasset, ref exportCursor, Names );
			export.ObjectFlags = ReadUInt32( uasset, ref exportCursor );
			export.SerialSize = ReadInt64( uasset, ref exportCursor );
			export.SerialOffset = ReadInt64( uasset, ref exportCursor );
			ReadInt( uasset, ref exportCursor ); // ForcedExport
			ReadInt( uasset, ref exportCursor ); // NotForClient
			ReadInt( uasset, ref exportCursor ); // NotForServer
			exportCursor += 16; // PackageGuid
			export.PackageFlags = ReadUInt32( uasset, ref exportCursor );
			export.NotAlwaysLoaded = ReadInt( uasset, ref exportCursor ) != 0;
			export.IsAsset = ReadInt( uasset, ref exportCursor ) != 0;
			exportCursor += 20; // dependency counts
			if ( exportCursor > uasset.Length ) throw new InvalidDataException( $"Truncated export table in {packagePath}" );
			export.ClassName = ResolveClassName( export.ClassIndex );
			Exports.Add( export );
		}

		foreach ( var import in Imports )
			import.PackagePath = ResolveImportPackage( import );
	}

	public UeExport? FindExport( string objectName )
	{
		foreach ( var export in Exports )
			if ( string.Equals( export.ObjectName, objectName, StringComparison.OrdinalIgnoreCase ) ) return export;
		return null;
	}

	public UeExport? FindExportByClass( string className )
	{
		foreach ( var export in Exports )
			if ( string.Equals( export.ClassName, className, StringComparison.OrdinalIgnoreCase ) ) return export;
		return null;
	}

	public string ResolveClassName( int packageIndex )
	{
		if ( packageIndex == 0 ) return string.Empty;
		if ( packageIndex < 0 )
		{
			var index = -packageIndex - 1;
			return index >= 0 && index < Imports.Count ? Imports[index].ObjectName : string.Empty;
		}
		var e = packageIndex - 1;
		return e >= 0 && e < Exports.Count ? Exports[e].ObjectName : string.Empty;
	}

	public string ResolveObjectPackagePath( int packageIndex )
	{
		if ( packageIndex < 0 )
		{
			var index = -packageIndex - 1;
			if ( index < 0 || index >= Imports.Count ) return string.Empty;
			return ResolveImportContainerPackage( index, 0 );
		}
		if ( packageIndex > 0 )
			return PackagePath;
		return string.Empty;
	}

	string ResolveImportPackage( UeImport import )
	{
		var index = Imports.IndexOf( import );
		return index >= 0 ? ResolveImportContainerPackage( index, 0 ) : string.Empty;
	}

	string ResolveImportContainerPackage( int importIndex, int depth )
	{
		if ( depth > 64 || importIndex < 0 || importIndex >= Imports.Count ) return string.Empty;
		var import = Imports[importIndex];
		if ( import.OuterIndex == 0 )
			return import.ObjectName;
		if ( import.OuterIndex < 0 )
		{
			var outerIndex = -import.OuterIndex - 1;
			if ( outerIndex < 0 || outerIndex >= Imports.Count ) return string.Empty;
			var outer = Imports[outerIndex];
			if ( outer.OuterIndex == 0 && outer.ClassName.Equals( "Package", StringComparison.OrdinalIgnoreCase ) )
				return outer.ObjectName;
			if ( outer.OuterIndex == 0 && outer.ObjectName.StartsWith( "/", StringComparison.Ordinal ) )
				return outer.ObjectName;
			return ResolveImportContainerPackage( outerIndex, depth + 1 );
		}
		return PackagePath;
	}

	public string ResolveImportPackagePath( int packageIndex )
	{
		if ( packageIndex < 0 )
		{
			var index = -packageIndex - 1;
			if ( index >= 0 && index < Imports.Count ) return Imports[index].PackagePath;
		}
		return string.Empty;
	}

	public byte[]? ReadExportData( UeExport export )
	{
		if ( export.SerialSize < 0 || export.SerialSize > int.MaxValue ) return null;
		if ( export.SerialOffset >= TotalHeaderSize )
		{
			var offset = export.SerialOffset - TotalHeaderSize;
			if ( offset < 0 || offset + export.SerialSize > Uexp.Length ) return null;
			var data = new byte[export.SerialSize];
			Buffer.BlockCopy( Uexp, (int)offset, data, 0, data.Length );
			return data;
		}
		if ( export.SerialOffset < 0 || export.SerialOffset + export.SerialSize > Uasset.Length ) return null;
		var result = new byte[export.SerialSize];
		Buffer.BlockCopy( Uasset, (int)export.SerialOffset, result, 0, result.Length );
		return result;
	}

	public UeStruct GetProperties( UeExport export )
	{
		lock ( export )
		{
			if ( export.PropertyStruct != null ) return export.PropertyStruct;
			var data = ReadExportData( export ) ?? throw new InvalidDataException( $"Export data out of bounds for {export.ObjectName} in {PackagePath}" );
			var cursor = 0;
			var property = new UeStruct();
			ParseTagStream( data, ref cursor, data.Length, property );
			export.Properties = property.Properties;
			export.PropertyStruct = property;
			export.TagEnd = cursor;
			return property;
		}
	}

	public byte[] GetExportDataWithProperties( UeExport export, out int tagEnd )
	{
		lock ( export )
		{
			var data = ReadExportData( export ) ?? throw new InvalidDataException( $"Export data out of bounds for {export.ObjectName} in {PackagePath}" );
			if ( export.PropertyStruct == null )
			{
				var cursor = 0;
				var property = new UeStruct();
				ParseTagStream( data, ref cursor, data.Length, property );
				export.Properties = property.Properties;
				export.PropertyStruct = property;
				export.TagEnd = cursor;
			}
			tagEnd = export.TagEnd;
			return data;
		}
	}

	public static void SkipObjectGuid( byte[] data, ref int cursor, int end )
	{
		if ( cursor + 4 > end ) throw new InvalidDataException( "Truncated object GUID flag" );
		var hasGuid = ReadUInt32( data, ref cursor ) != 0;
		if ( hasGuid )
		{
			if ( cursor + 16 > end ) throw new InvalidDataException( "Truncated object GUID" );
			cursor += 16;
		}
	}

	public static UeBulkDataHeader ReadBulkDataHeader( byte[] data, ref int cursor, string context )
	{
		if ( cursor + 20 > data.Length ) throw new InvalidDataException( $"Truncated bulk data header in {context}" );
		var header = new UeBulkDataHeader { Flags = ReadUInt32( data, ref cursor ) };
		var size64 = ( header.Flags & ( 1u << 13 ) ) != 0;
		if ( size64 )
		{
			header.ElementCount = checked( (int)ReadInt64( data, ref cursor ) );
			header.SizeOnDisk = checked( (int)ReadInt64( data, ref cursor ) );
		}
		else
		{
			header.ElementCount = ReadInt( data, ref cursor );
			header.SizeOnDisk = checked( (int)ReadUInt32( data, ref cursor ) );
		}
		header.Offset = ReadInt64( data, ref cursor );
		if ( ( header.Flags & ( 1u << 15 ) ) != 0 ) cursor += 2; // BadDataVersion
		if ( ( header.Flags & ( 1u << 14 ) ) != 0 ) // DuplicateNonOptionalPayload
		{
			cursor += 4;
			cursor += size64 ? 8 : 4;
			cursor += 8;
		}
		if ( cursor > data.Length ) throw new InvalidDataException( $"Truncated bulk data header in {context}" );
		return header;
	}

	public byte[] ReadBulkData( byte[] data, ref int cursor, out int elementCount, out uint flags, string context )
	{
		var header = ReadBulkDataHeader( data, ref cursor, context );
		elementCount = header.ElementCount;
		flags = header.Flags;
		if ( header.SizeOnDisk <= 0 || ( header.Flags & ( 1u << 5 ) ) != 0 ) return [];

		const uint payloadInSeparateFile = 1u << 8;
		const uint memoryMappedPayload = 1u << 12;
		const uint optionalPayload = 1u << 11;
		var external = ( header.Flags & ( payloadInSeparateFile | memoryMappedPayload ) ) != 0;
		if ( external )
		{
			if ( Bulk == null ) throw new InvalidDataException( $"External bulk data requested without a source in {context}" );
			var bulkOffset = header.Offset + ( ( header.Flags & ( 1u << 16 ) ) != 0 ? 0 : BulkDataStartOffset );
			if ( bulkOffset < 0 ) throw new InvalidDataException( $"Negative external bulk offset in {context}" );
			try
			{
				return Bulk.ReadBulk( PackagePath, bulkOffset, header.SizeOnDisk );
			}
			catch ( Exception ex ) when ( ( header.Flags & optionalPayload ) != 0 && ex is FileNotFoundException or InvalidDataException )
			{
				// Optional DLC payloads are absent when the optional pak does not contain the asset.
				return [];
			}
		}

		if ( cursor + header.SizeOnDisk > data.Length )
		{
			if ( ( header.Flags & optionalPayload ) != 0 ) return [];
			throw new InvalidDataException( $"Bulk payload out of bounds in {context}" );
		}
		var result = new byte[header.SizeOnDisk];
		Buffer.BlockCopy( data, cursor, result, 0, result.Length );
		cursor += header.SizeOnDisk;
		return result;
	}

	public void ParseTagStream( byte[] data, ref int cursor, int end, UeStruct target )
	{
		var guard = 0;
		while ( cursor < end )
		{
			if ( ++guard > 1_000_000 ) throw new InvalidDataException( $"Property stream loop in {PackagePath}" );
			var tagStart = cursor;
			var prop = ReadProperty( data, ref cursor, end );
			if ( prop == null ) break;
			target.Properties.Add( prop );
			if ( cursor <= tagStart ) throw new InvalidDataException( $"Property parser stalled in {PackagePath}" );
		}
	}

	UeProperty? ReadProperty( byte[] data, ref int cursor, int end )
	{
		if ( cursor + 8 > end ) throw new InvalidDataException( $"Truncated property name in {PackagePath}" );
		var name = ReadFName( data, ref cursor, Names );
		if ( name == "None" ) return null;
		if ( cursor + 20 > end ) throw new InvalidDataException( $"Truncated property tag {name} in {PackagePath}" );
		var type = ReadFName( data, ref cursor, Names );
		var size = ReadInt( data, ref cursor );
		var arrayIndex = ReadInt( data, ref cursor );
		if ( size < 0 || cursor + size > end + 64 ) throw new InvalidDataException( $"Invalid property size {size} for {name} in {PackagePath}" );

		var prop = new UeProperty { Name = name, Type = type, Size = size, ArrayIndex = arrayIndex };
		var boolTagValue = false;
		switch ( type )
		{
			case "StructProperty":
				prop.StructName = ReadFName( data, ref cursor, Names );
				cursor += 16; // StructGuid
				break;
			case "BoolProperty":
				if ( cursor >= end ) throw new InvalidDataException( $"Truncated bool property {name} in {PackagePath}" );
				boolTagValue = data[cursor++] != 0;
				break;
			case "ByteProperty":
			case "EnumProperty":
				prop.EnumName = ReadFName( data, ref cursor, Names );
				break;
			case "ArrayProperty":
			case "SetProperty":
				prop.InnerType = ReadFName( data, ref cursor, Names );
				break;
			case "MapProperty":
				prop.InnerType = ReadFName( data, ref cursor, Names );
				ReadFName( data, ref cursor, Names );
				break;
		}

		if ( cursor >= end ) throw new InvalidDataException( $"Truncated property tag {name} in {PackagePath}" );
		var hasGuid = data[cursor++] != 0;
		if ( hasGuid ) cursor += 16;
		if ( cursor + size > end ) throw new InvalidDataException( $"Property {name} size {size} exceeds export in {PackagePath}" );

		var valueStart = cursor;
		var valueEnd = valueStart + size;
		DecodePropertyValue( prop, data, ref cursor, valueStart, valueEnd, boolTagValue );
		cursor = valueEnd;
		return prop;
	}

	void DecodePropertyValue( UeProperty prop, byte[] data, ref int cursor, int valueStart, int valueEnd, bool boolTagValue )
	{
		cursor = valueStart;
		var size = valueEnd - valueStart;
		switch ( prop.Type )
		{
			case "IntProperty":
				prop.Kind = UePropertyKind.Int;
				if ( size >= 4 ) prop.IntValue = ReadInt( data, ref cursor );
				else prop.Raw = Slice( data, valueStart, size );
				break;
			case "UInt32Property":
				prop.Kind = UePropertyKind.Int;
				if ( size >= 4 ) prop.IntValue = unchecked( (int)ReadUInt32( data, ref cursor ) );
				break;
			case "Int16Property":
				prop.Kind = UePropertyKind.Int;
				if ( size >= 2 ) prop.IntValue = BinaryPrimitives.ReadInt16LittleEndian( data.AsSpan( cursor ) );
				break;
			case "Int8Property":
				prop.Kind = UePropertyKind.Int;
				if ( size >= 1 ) prop.IntValue = (sbyte)data[cursor];
				break;
			case "Int64Property":
				prop.Kind = UePropertyKind.Int;
				if ( size >= 8 ) prop.IntValue = checked( (int)ReadInt64( data, ref cursor ) );
				break;
			case "FloatProperty":
				prop.Kind = UePropertyKind.Float;
				if ( size >= 4 ) prop.FloatValue = ReadSingle( data, ref cursor );
				break;
			case "DoubleProperty":
				prop.Kind = UePropertyKind.Float;
				if ( size >= 8 ) prop.FloatValue = (float)ReadDouble( data, ref cursor );
				break;
			case "BoolProperty":
				prop.Kind = UePropertyKind.Bool;
				// UE4.22 bool properties store their value in the tag metadata; some packages also emit one value byte.
				prop.BoolValue = size > 0 ? data[valueStart] != 0 : boolTagValue;
				break;
			case "ByteProperty":
				if ( ( !string.IsNullOrEmpty( prop.EnumName ) && !prop.EnumName.Equals( "None", StringComparison.OrdinalIgnoreCase ) ) && size >= 8 )
				{
					prop.Kind = UePropertyKind.Name;
					prop.StringValue = ReadFName( data, ref cursor, Names );
				}
				else
				{
					prop.Kind = UePropertyKind.Byte;
					if ( size >= 1 ) prop.ByteValue = data[cursor++];
				}
				break;
			case "EnumProperty":
				prop.Kind = UePropertyKind.Name;
				if ( size >= 8 ) prop.StringValue = ReadFName( data, ref cursor, Names );
				else if ( size >= 1 ) { prop.ByteValue = data[cursor]; prop.StringValue = prop.ByteValue.ToString(); }
				break;
			case "NameProperty":
				prop.Kind = UePropertyKind.Name;
				if ( size >= 8 ) prop.StringValue = ReadFName( data, ref cursor, Names );
				break;
			case "StrProperty":
			case "AnsiStrProperty":
			case "Utf8StrProperty":
				prop.Kind = UePropertyKind.String;
				if ( size > 0 ) prop.StringValue = ReadFString( data, ref cursor );
				break;
			case "ObjectProperty":
			case "ClassProperty":
			case "InterfaceProperty":
			case "WeakObjectProperty":
			case "LazyObjectProperty":
				prop.Kind = UePropertyKind.ObjectRef;
				if ( size >= 4 ) prop.ObjectRef = ReadInt( data, ref cursor );
				break;
			case "SoftObjectProperty":
			case "SoftClassProperty":
				prop.Kind = UePropertyKind.String;
				prop.StructName = "SoftObjectPath";
				prop.Raw = Slice( data, valueStart, size );
				if ( size >= 4 )
				{
					var index = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( valueStart ) );
					if ( index >= 0 && index < Names.Length )
					{
						var path = Names[index];
						var dot = path.LastIndexOf( '.' );
						if ( dot > path.LastIndexOf( '/' ) ) path = path[..dot];
						prop.StringValue = path;
					}
				}
				break;
			case "TextProperty":
				prop.Kind = UePropertyKind.String;
				if ( TryDecodeText( data, valueStart, valueEnd, out var text ) ) prop.StringValue = text;
				else
				{
					prop.Kind = UePropertyKind.Raw;
					prop.Raw = Slice( data, valueStart, size );
				}
				break;
			case "StructProperty":
				DecodeStruct( prop, data, valueStart, valueEnd );
				break;
			case "ArrayProperty":
				DecodeArray( prop, data, valueStart, valueEnd );
				break;
			default:
				prop.Kind = UePropertyKind.Raw;
				prop.Raw = Slice( data, valueStart, size );
				break;
		}
	}

	static bool TryDecodeText( byte[] data, int valueStart, int valueEnd, out string text )
	{
		text = string.Empty;
		// UE4.22 cooked FText: flags/history header, localization key FString, then the display FString.
		for ( var header = 10; header <= 14; header += 4 )
		{
			var probe = valueStart + header;
			if ( probe + 4 > valueEnd ) continue;
			try
			{
				ReadFString( data, ref probe );
				var value = ReadFString( data, ref probe );
				if ( probe == valueEnd && !string.IsNullOrEmpty( value ) )
				{
					text = value;
					return true;
				}
			}
			catch ( InvalidDataException )
			{
				// Try the next header size or fall back to the trailing string.
			}
		}
		for ( var length = 1; length <= valueEnd - valueStart - 4; length++ )
		{
			var probe = valueEnd - length - 4;
			if ( probe < valueStart || BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( probe ) ) != length ) continue;
			if ( data[valueEnd - 1] != 0 ) continue;
			var cursor = probe;
			try
			{
				var value = ReadFString( data, ref cursor );
				if ( cursor == valueEnd && !string.IsNullOrEmpty( value ) )
				{
					text = value;
					return true;
				}
			}
			catch ( InvalidDataException )
			{
			}
		}
		return false;
	}

	void DecodeStruct( UeProperty prop, byte[] data, int valueStart, int valueEnd )
	{
		var size = valueEnd - valueStart;
		prop.Raw = Slice( data, valueStart, size );
		if ( IsRawStruct( prop.StructName ) )
		{
			prop.Kind = UePropertyKind.Struct;
			return;
		}

		// Unknown structs in these cooked packages are serialized as a tagged property stream ending in None.
		var probe = valueStart;
		try
		{
			var nested = new UeStruct();
			ParseTagStream( data, ref probe, valueEnd, nested );
			var endedOnNone = probe >= valueEnd - 8 && probe <= valueEnd && EndsWithNoneName( data, probe );
			if ( probe == valueEnd || endedOnNone )
			{
				prop.Kind = UePropertyKind.Struct;
				prop.Struct = nested;
				prop.Raw = null;
				return;
			}
		}
		catch ( InvalidDataException )
		{
			// fall through to raw
		}

		prop.Kind = UePropertyKind.Struct;
		prop.Struct = null;
		prop.Raw = Slice( data, valueStart, size );
	}

	bool EndsWithNoneName( byte[] data, int afterCursor )
	{
		if ( afterCursor < 8 ) return false;
		var index = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( afterCursor - 8 ) );
		return index >= 0 && index < Names.Length && Names[index].Equals( "None", StringComparison.OrdinalIgnoreCase );
	}

	public static bool TryGetRawStructSize( string name, out int size )
	{
		size = name switch
		{
			"Vector" or "Rotator" or "IntVector" or "Vector3f" or "Rotator3f" => 12,
			"Vector2D" or "IntPoint" or "IntVector2" or "Vector2f" => 8,
			"LinearColor" or "Quat" or "Guid" or "GUID" or "IntVector4" or "TwoVectors" => 16,
			"Color" => 4,
			"Matrix" or "Transform3f" or "Transform3d" => 64,
			_ => 0
		};
		return size > 0;
	}

	static bool IsRawStruct( string name ) => name switch
	{
		"Vector" or "Vector3f" or "Rotator" or "Rotator3f" or "Vector2D" or "Vector2f" or "LinearColor" or "Color"
			or "Guid" or "GUID" or "Quat" or "Matrix" or "IntPoint"
			or "IntVector" or "IntVector2" or "IntVector4" or "ExpressionInput" or "SoftObjectPath" or "SoftClassPath"
			or "StringAssetReference" or "StringClassReference" or "Vector_NetQuantize" or "Vector_NetQuantize10"
			or "Vector_NetQuantize100" or "Vector_NetQuantizeNormal" or "TwoVectors" or "Transform3f" or "Transform3d" => true,
		_ => false
	};

	void DecodeArray( UeProperty prop, byte[] data, int valueStart, int valueEnd )
	{
		prop.Kind = UePropertyKind.Array;
		prop.Elements = [];
		var cursor = valueStart;
		if ( cursor + 4 > valueEnd ) { prop.Raw = Slice( data, valueStart, valueEnd - valueStart ); return; }
		var count = ReadInt( data, ref cursor );
		if ( count < 0 || count > 10_000_000 ) throw new InvalidDataException( $"Invalid array count {count} for {prop.Name} in {PackagePath}" );
		if ( count == 0 ) return;

		var innerType = prop.InnerType;
		var innerStructName = string.Empty;
		if ( innerType == "StructProperty" )
		{
			// A single inline property tag metadata block precedes the struct elements.
			var inner = ReadPropertyHeaderOnly( data, ref cursor, valueEnd );
			if ( inner == null ) throw new InvalidDataException( $"Missing inner struct tag for {prop.Name} in {PackagePath}" );
			innerStructName = inner.StructName;
		}

		try
		{
		for ( var i = 0; i < count; i++ )
		{
			if ( cursor > valueEnd ) throw new InvalidDataException( $"Array {prop.Name} overran its size in {PackagePath}" );
			var element = new UeProperty { Name = prop.Name, Type = innerType, InnerType = innerType };
			switch ( innerType )
			{
				case "StructProperty":
					element.StructName = innerStructName;
					if ( TryGetRawStructSize( innerStructName, out var rawStructSize ) )
					{
						if ( cursor + rawStructSize > valueEnd ) throw new InvalidDataException( $"Truncated raw struct array {prop.Name} in {PackagePath}" );
						element.Kind = UePropertyKind.Struct;
						element.Raw = Slice( data, cursor, rawStructSize );
						cursor += rawStructSize;
					}
					else
					{
						DecodeStructInArray( element, data, ref cursor, valueEnd );
					}
					break;
				case "ObjectProperty":
				case "ClassProperty":
				case "WeakObjectProperty":
				case "LazyObjectProperty":
					element.Kind = UePropertyKind.ObjectRef;
					if ( cursor + 4 > valueEnd ) throw new InvalidDataException( $"Truncated object array {prop.Name} in {PackagePath}" );
					element.ObjectRef = ReadInt( data, ref cursor );
					break;
				case "FloatProperty":
					element.Kind = UePropertyKind.Float;
					element.FloatValue = ReadSingle( data, ref cursor );
					break;
				case "IntProperty":
					element.Kind = UePropertyKind.Int;
					element.IntValue = ReadInt( data, ref cursor );
					break;
				case "NameProperty":
					element.Kind = UePropertyKind.Name;
					element.StringValue = ReadFName( data, ref cursor, Names );
					break;
				case "StrProperty":
					element.Kind = UePropertyKind.String;
					element.StringValue = ReadFString( data, ref cursor );
					break;
				case "BoolProperty":
					element.Kind = UePropertyKind.Bool;
					if ( cursor >= valueEnd ) throw new InvalidDataException( $"Truncated bool array {prop.Name} in {PackagePath}" );
					element.BoolValue = data[cursor++] != 0;
					break;
				case "ByteProperty":
					element.Kind = UePropertyKind.Byte;
					if ( cursor >= valueEnd ) throw new InvalidDataException( $"Truncated byte array {prop.Name} in {PackagePath}" );
					element.ByteValue = data[cursor++];
					break;
				default:
					prop.Elements = null;
					prop.Raw = Slice( data, valueStart, valueEnd - valueStart );
					cursor = valueEnd;
					return;
			}
			prop.Elements.Add( element );
		}
		}
		catch ( InvalidDataException )
		{
			prop.Elements = null;
			prop.Raw = Slice( data, valueStart, valueEnd - valueStart );
			cursor = valueEnd;
			return;
		}
		cursor = valueEnd;
	}

	void DecodeStructInArray( UeProperty element, byte[] data, ref int cursor, int valueEnd )
	{
		var probe = cursor;
		if ( IsRawStruct( element.StructName ) )
			throw new InvalidDataException( $"Raw struct array {element.StructName} is unsupported in {PackagePath}" );
		var nested = new UeStruct();
		var ended = false;
		while ( probe + 8 <= valueEnd )
		{
			var saved = probe;
			var name = ReadFName( data, ref probe, Names );
			if ( name == "None" ) { ended = true; break; }
			probe = saved;
			var prop = ReadProperty( data, ref probe, valueEnd );
			if ( prop == null ) { ended = true; break; }
			nested.Properties.Add( prop );
		}
		if ( !ended || probe > valueEnd )
			throw new InvalidDataException( $"Could not parse struct array element {element.StructName} in {PackagePath}" );
		element.Kind = UePropertyKind.Struct;
		element.Struct = nested;
		element.Raw = null;
		cursor = probe;
	}

	UeProperty? ReadPropertyHeaderOnly( byte[] data, ref int cursor, int end )
	{
		if ( cursor + 8 > end ) throw new InvalidDataException( $"Truncated inner property name in {PackagePath}" );
		var name = ReadFName( data, ref cursor, Names );
		if ( name == "None" ) return null;
		if ( cursor + 20 > end ) throw new InvalidDataException( $"Truncated inner property tag in {PackagePath}" );
		var type = ReadFName( data, ref cursor, Names );
		var size = ReadInt( data, ref cursor );
		var arrayIndex = ReadInt( data, ref cursor );
		var prop = new UeProperty { Name = name, Type = type, Size = size, ArrayIndex = arrayIndex };
		switch ( type )
		{
			case "StructProperty":
				prop.StructName = ReadFName( data, ref cursor, Names );
				cursor += 16;
				break;
			case "BoolProperty":
				cursor += 1;
				break;
			case "ByteProperty":
			case "EnumProperty":
				ReadFName( data, ref cursor, Names );
				break;
			case "ArrayProperty":
			case "SetProperty":
				prop.InnerType = ReadFName( data, ref cursor, Names );
				break;
			case "MapProperty":
				ReadFName( data, ref cursor, Names );
				ReadFName( data, ref cursor, Names );
				break;
		}
		if ( cursor >= end ) throw new InvalidDataException( $"Truncated inner property tag metadata in {PackagePath}" );
		var hasGuid = data[cursor++] != 0;
		if ( hasGuid ) cursor += 16;
		return prop;
	}

	byte[] Slice( byte[] data, int start, int length )
	{
		var result = new byte[length];
		if ( length > 0 ) Buffer.BlockCopy( data, start, result, 0, length );
		return result;
	}

	public static string ReadFName( byte[] data, ref int cursor, string[] names )
	{
		if ( cursor + 8 > data.Length ) throw new InvalidDataException( "Truncated FName" );
		var index = ReadInt( data, ref cursor );
		var number = ReadInt( data, ref cursor );
		if ( index < 0 || index >= names.Length ) throw new InvalidDataException( $"FName index {index} out of range" );
		var text = names[index];
		return number == 0 ? text : $"{text}_{number - 1}";
	}

	public static string ReadFString( byte[] data, ref int cursor )
	{
		if ( cursor + 4 > data.Length ) throw new InvalidDataException( "Truncated FString length" );
		var length = ReadInt( data, ref cursor );
		if ( length == 0 ) return string.Empty;
		if ( length == int.MinValue ) throw new InvalidDataException( "Corrupt FString length" );
		if ( length < 0 )
		{
			var bytes = checked( -length * 2 );
			if ( cursor + bytes > data.Length ) throw new InvalidDataException( "FString out of bounds" );
			var text = Encoding.Unicode.GetString( data, cursor, bytes );
			cursor += bytes;
			return text.TrimEnd( '\0' );
		}
		if ( cursor + length > data.Length ) throw new InvalidDataException( "FString out of bounds" );
		var ansi = Encoding.Latin1.GetString( data, cursor, length );
		cursor += length;
		return ansi.TrimEnd( '\0' );
	}

	public static int ReadInt( byte[] data, ref int cursor )
	{
		if ( cursor + 4 > data.Length ) throw new InvalidDataException( "Unexpected end of package" );
		var value = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( cursor ) );
		cursor += 4;
		return value;
	}

	public static uint ReadUInt32( byte[] data, ref int cursor )
	{
		if ( cursor + 4 > data.Length ) throw new InvalidDataException( "Unexpected end of package" );
		var value = BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( cursor ) );
		cursor += 4;
		return value;
	}

	public static long ReadInt64( byte[] data, ref int cursor )
	{
		if ( cursor + 8 > data.Length ) throw new InvalidDataException( "Unexpected end of package" );
		var value = BinaryPrimitives.ReadInt64LittleEndian( data.AsSpan( cursor ) );
		cursor += 8;
		return value;
	}

	public static float ReadSingle( byte[] data, ref int cursor )
	{
		if ( cursor + 4 > data.Length ) throw new InvalidDataException( "Unexpected end of package" );
		var value = BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( cursor ) );
		cursor += 4;
		return value;
	}

	public static double ReadDouble( byte[] data, ref int cursor )
	{
		if ( cursor + 8 > data.Length ) throw new InvalidDataException( "Unexpected end of package" );
		var value = BinaryPrimitives.ReadDoubleLittleEndian( data.AsSpan( cursor ) );
		cursor += 8;
		return value;
	}
}
