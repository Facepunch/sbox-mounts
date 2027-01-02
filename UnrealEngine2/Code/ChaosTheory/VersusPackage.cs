using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnrealEngine2.Formats;

namespace UnrealEngine2.ChaosTheory;

// The multiplayer executable uses a different UE2 branch. Its name references
// include a numeric symbol after the usual table index. Use that second field
// to follow references without interpreting any of the name strings.
internal sealed class VersusPackage
{
	internal sealed record Entry( int Symbol, int Parent, int Kind, int Offset, int Size, bool Actor );
	internal readonly record struct Property( int Key, int Type, long End, bool Enabled, int Slot );
	readonly int[] lengths;
	readonly Dictionary<int, int> symbols = new();
	readonly Dictionary<int, Entry> objects = new();

	internal string File { get; }
	internal string Name { get; }
	internal IEnumerable<int> Exports => objects.Keys.Where( i => i > 0 );
	internal IEnumerable<int> Imports => objects.Keys.Where( i => i < 0 );
	internal Entry this[int id] => objects[id];
	internal int Length( int symbol ) => lengths[symbols[symbol]];
	internal int Kind( int id ) => id < 0 ? this[id].Kind : this[id].Kind == 0 ? 0 : this[this[id].Kind].Symbol;

	internal static byte[] Read( Stream file, bool compressed = false )
	{
		if ( file.Length is < 40 or > 64 * 1024 * 1024 ) throw new InvalidDataException( "Invalid Versus file size." );
		if ( !compressed )
		{
			var bytes = new byte[(int)file.Length];
			file.ReadExactly( bytes );
			return bytes;
		}

		using var header = new BinaryReader( file, System.Text.Encoding.UTF8, leaveOpen: true );
		int size = header.ReadInt32();
		if ( size is < 40 or > 64 * 1024 * 1024 || header.ReadInt32() != file.Length - 8 )
			throw new InvalidDataException( "Invalid compressed level size." );
		int method = header.ReadByte(), flags = header.ReadByte();
		if ( (method & 15) != 8 || (method >> 4) > 7 || (flags & 32) != 0 || (method * 256 + flags) % 31 != 0 )
			throw new InvalidDataException( "Unsupported level compression." );
		using var stream = new DeflateStream( file, CompressionMode.Decompress, leaveOpen: true );
		var data = new byte[size];
		stream.ReadExactly( data );
		if ( stream.ReadByte() != -1 ) throw new InvalidDataException( "Excess level data." );
		return data;
	}

	internal VersusPackage( string file, byte[] bytes )
	{
		File = file;
		Name = Path.GetFileNameWithoutExtension( file ).ToLowerInvariant();
		using var stream = new MemoryStream( bytes, writable: false );
		using var reader = new BinaryReader( stream );
		if ( reader.ReadUInt32() != 0x9e2a83c1 || reader.ReadInt32() != 175 )
			throw new InvalidDataException( "Unsupported Versus package." );
		reader.ReadUInt32();
		var names = Table( 5 );
		var exports = Table( 13 );
		var imports = Table( 10 );
		stream.Position = names.Offset;
		lengths = new int[names.Count];
		for ( int i = 0; i < lengths.Length; i++ )
		{
			int length = reader.ReadIndex();
			if ( length is < 0 or > 65536 || length + 4 > stream.Length - stream.Position )
				throw new InvalidDataException( "Invalid symbol length." );
			lengths[i] = length;
			stream.Position += length + 4;
		}

		stream.Position = imports.Offset;
		for ( int i = 1; i <= imports.Count; i++ )
		{
			Symbol( reader );
			int kind = Symbol( reader );
			int owner = reader.ReadInt32();
			objects.Add( -i, new( Symbol( reader ), owner, kind, 0, 0, false ) );
		}
		stream.Position = exports.Offset;
		for ( int i = 1; i <= exports.Count; i++ )
		{
			int kind = reader.ReadIndex();
			reader.ReadIndex(); // Super
			int owner = reader.ReadInt32();
			int name = Symbol( reader );
			uint flags = reader.ReadUInt32();
			int size = reader.ReadIndex();
			int offset = size == 0 ? 0 : reader.ReadIndex();
			if ( offset < 0 || size < 0 || offset > bytes.Length - size )
				throw new InvalidDataException( "Invalid Versus export range." );
			objects.Add( i, new( name, owner, kind, offset, size, (flags & 0x02000000) != 0 ) );
		}

		(int Count, int Offset) Table( int stride )
		{
			int count = reader.ReadInt32(), offset = reader.ReadInt32();
			if ( count is < 0 or > 250000 || offset < 0 || offset > bytes.Length - count * stride )
				throw new InvalidDataException( "Invalid Versus table." );
			return (count, offset);
		}
	}

	int Symbol( BinaryReader reader )
	{
		int index = reader.ReadIndex(), id = reader.ReadIndex();
		if ( (uint)index >= lengths.Length ) throw new InvalidDataException( "Invalid Versus symbol." );
		symbols.TryAdd( id, index );
		return id;
	}

	internal string ObjectPath( int id )
	{
		string path = this[id].Symbol.ToString();
		while ( (id = this[id].Parent) != 0 )
		{
			if ( path.Length > 200 ) throw new InvalidDataException( "Cyclic object path." );
			path = $"{this[id].Symbol}/{path}";
		}
		return path;
	}

	internal BinaryReader Open( byte[] bytes, int id )
	{
		var row = this[id];
		var reader = new BinaryReader( new MemoryStream( bytes, row.Offset, row.Size, writable: false ) );
		if ( row.Actor )
		{
			int node = reader.ReadIndex();
			reader.ReadIndex();
			reader.BaseStream.Position += 12;
			if ( node != 0 ) reader.ReadIndex();
		}
		return reader;
	}

	// Name, delegate and nested property sizes in the tag refer to the
	// in-memory types. Consume their serialized elements to find the next tag.
	internal IEnumerable<Property> Properties( BinaryReader reader, int depth = 0 )
	{
		if ( depth > 12 ) throw new InvalidDataException( "Nested Versus properties." );
		var stream = reader.BaseStream;
		while ( true )
		{
			int key = Symbol( reader );
			if ( key == 0 ) yield break;
			int flags = reader.ReadByte();
			int type = flags & 15;
			int kind = type == 10 ? Symbol( reader ) : 0;
			int size = ((flags >> 4) & 7) switch
			{
				0 => 1,
				1 => 2,
				2 => 4,
				3 => 12,
				4 => 16,
				5 => reader.ReadByte(),
				6 => reader.ReadUInt16(),
				_ => reader.ReadInt32()
			};
			int slot = 0;
			if ( type != 3 && (flags & 128) != 0 )
			{
				slot = reader.ReadByte();
				stream.Position += slot >= 192 ? 3 : slot >= 128 ? 1 : 0;
			}
			long at = stream.Position;
			if ( type == 3 ) size = 0;
			else if ( type is 6 or 7 )
			{
				if ( type == 7 ) reader.ReadIndex();
				Symbol( reader );
			}
			else if ( type == 10 && kind is 1049 or 989 or 9000 or 91 or 1056 or 1055 or 1000 or 1015 or 1289648 )
				SkipStruct();
			else if ( type == 9 && key is 1292148 or 1292532 or 1283597 or 1293215 or 1293991 or 1294122 )
			{
				int count = ArraySize();
				for ( int i = 0; i < count; i++ ) Symbol( reader );
			}
			else if ( type == 9 && key is 42 or 1289755 or 1282936 or 1289985 or 1285658 or 1289754 or 1286814 or
				1282934 or 1292050 or 1292146 or 1285083 or 1292787 or 1292719 or 1288140 or 1288153 or 1285670 or
				1292518 or 1292779 or 1292827 or 1292828 )
			{
				int count = ArraySize();
				for ( int i = 0; i < count; i++ ) SkipStruct();
			}
			long end = stream.Position == at ? at + size : stream.Position;
			if ( end < at || end > stream.Length ) throw new InvalidDataException( "Invalid Versus property size." );
			stream.Position = at;
			yield return new( key, type, end, (flags & 128) != 0, slot );
			if ( stream.Position > end ) throw new InvalidDataException( "Short Versus property." );
			stream.Position = end;
		}

		void SkipStruct()
		{
			foreach ( var field in Properties( reader, depth + 1 ) ) stream.Position = field.End;
		}

		int ArraySize()
		{
			int count = reader.ReadIndex();
			if ( count is < 0 or > 65536 || count > stream.Length - stream.Position )
				throw new InvalidDataException( "Invalid property array." );
			return count;
		}
	}
}
