using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace UnrealEngine4.Formats;

public sealed class AssetRecord
{
	public required string PackagePath { get; init; }
	public required string AssetClass { get; init; }
	public required string AssetName { get; init; }
	public IReadOnlyDictionary<string, string> Tags { get; init; } = new Dictionary<string, string>();
}

public static class AssetRegistry
{
	static readonly byte[] VersionGuid = [0xE7, 0x9E, 0x7F, 0x71, 0x3A, 0x49, 0xB0, 0xE9, 0x32, 0x91, 0xB3, 0x88, 0x07, 0x81, 0x38, 0x1B];

	public static List<AssetRecord> Read( byte[] data, string name = "AssetRegistry.bin" )
	{
		if ( data.Length < 32 ) throw new InvalidDataException( $"Asset registry too short: {name}" );
		if ( !data.AsSpan( 0, 16 ).SequenceEqual( VersionGuid ) )
			throw new InvalidDataException( $"Unsupported asset registry GUID in {name}" );

		var cursor = 16;
		var version = ReadInt( data, ref cursor );
		if ( version < 0 || version > 7 )
			throw new InvalidDataException( $"Unsupported asset registry version {version} in {name}" );
		if ( version < 2 )
			throw new InvalidDataException( $"Asset registry version {version} has no name table in {name}" );

		var nameTableOffset = ReadInt64( data, ref cursor );
		if ( nameTableOffset <= 0 || nameTableOffset >= data.Length )
			throw new InvalidDataException( $"Invalid asset registry name table offset {nameTableOffset} in {name}" );

		var nameCursor = (int)nameTableOffset;
		var nameCount = ReadInt( data, ref nameCursor );
		if ( nameCount < 0 ) throw new InvalidDataException( $"Invalid asset registry name count in {name}" );
		var names = new string[nameCount];
		for ( var i = 0; i < nameCount; i++ )
		{
			names[i] = ReadFString( data, ref nameCursor );
			if ( nameCursor + 4 > data.Length ) throw new InvalidDataException( $"Truncated asset registry name hashes in {name}" );
			nameCursor += 4;
		}

		var assetCount = ReadInt( data, ref cursor );
		if ( assetCount < 0 || assetCount > 10_000_000 )
			throw new InvalidDataException( $"Invalid asset count {assetCount} in {name}" );

		var assets = new List<AssetRecord>( assetCount );
		for ( var i = 0; i < assetCount; i++ )
		{
			ReadFName( data, ref cursor, names ); // old object path
			ReadFName( data, ref cursor, names ); // package path (folder)
			var assetClass = ReadFName( data, ref cursor, names );
			var packageName = ReadFName( data, ref cursor, names );
			var assetName = ReadFName( data, ref cursor, names );

			var tagCount = ReadInt( data, ref cursor );
			if ( tagCount < 0 || tagCount > 1_000_000 ) throw new InvalidDataException( $"Invalid tag count in {name}" );
			Dictionary<string, string>? tags = tagCount > 0 ? new Dictionary<string, string>( tagCount, StringComparer.OrdinalIgnoreCase ) : null;
			for ( var t = 0; t < tagCount; t++ )
			{
				var key = ReadFName( data, ref cursor, names );
				var value = ReadFString( data, ref cursor );
				tags![key] = value;
			}

			var chunkCount = ReadInt( data, ref cursor );
			if ( chunkCount < 0 || chunkCount > 1_000_000 ) throw new InvalidDataException( $"Invalid chunk count in {name}" );
			cursor += chunkCount * 4;
			if ( cursor > data.Length ) throw new InvalidDataException( $"Truncated chunk array in {name}" );

			if ( version >= 6 )
			{
				if ( cursor + 4 > data.Length ) throw new InvalidDataException( $"Truncated package flags in {name}" );
				cursor += 4;
			}

			assets.Add( new AssetRecord
			{
				PackagePath = packageName,
				AssetClass = assetClass,
				AssetName = assetName,
				Tags = (IReadOnlyDictionary<string, string>?)tags ?? EmptyTags
			} );
		}
		return assets;
	}

	static readonly IReadOnlyDictionary<string, string> EmptyTags = new Dictionary<string, string>();

	static string ReadFName( byte[] data, ref int cursor, string[] names )
	{
		var index = ReadInt( data, ref cursor );
		var number = ReadInt( data, ref cursor );
		if ( index < 0 || index >= names.Length )
			throw new InvalidDataException( $"Asset registry FName index {index} out of range ({names.Length})" );
		var text = names[index];
		return number == 0 ? text : $"{text}_{number - 1}";
	}

	static string ReadFString( byte[] data, ref int cursor )
	{
		var length = ReadInt( data, ref cursor );
		if ( length == 0 ) return string.Empty;
		if ( length == int.MinValue ) throw new InvalidDataException( "Corrupt FString length" );
		if ( length < 0 )
		{
			var bytes = checked( -length * 2 );
			if ( cursor + bytes > data.Length ) throw new InvalidDataException( "Asset registry string out of bounds" );
			var text = Encoding.Unicode.GetString( data, cursor, bytes );
			cursor += bytes;
			return text.TrimEnd( '\0' );
		}
		else
		{
			if ( cursor + length > data.Length ) throw new InvalidDataException( "Asset registry string out of bounds" );
			var text = Encoding.Latin1.GetString( data, cursor, length );
			cursor += length;
			return text.TrimEnd( '\0' );
		}
	}

	static int ReadInt( byte[] data, ref int cursor )
	{
		if ( cursor + 4 > data.Length ) throw new InvalidDataException( "Unexpected end of asset registry" );
		var value = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( cursor ) );
		cursor += 4;
		return value;
	}

	static long ReadInt64( byte[] data, ref int cursor )
	{
		if ( cursor + 8 > data.Length ) throw new InvalidDataException( "Unexpected end of asset registry" );
		var value = BinaryPrimitives.ReadInt64LittleEndian( data.AsSpan( cursor ) );
		cursor += 8;
		return value;
	}
}
