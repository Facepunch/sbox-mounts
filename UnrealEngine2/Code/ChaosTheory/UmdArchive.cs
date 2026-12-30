using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnrealEngine2.Formats;

namespace UnrealEngine2.ChaosTheory;

internal static class UmdArchive
{
	internal const string Filename = "System/dynamic-pc.umd";

	internal readonly record struct Entry( string Name, int Offset, int Length )
	{
		// UE offsets in an embedded package are relative to the package,
		// including texture mip offsets, not to the UMD.
		internal MemoryStream Open( Stream file )
		{
			file.Position = Offset;
			var bytes = new byte[Length];
			file.ReadExactly( bytes );
			return new MemoryStream( bytes, writable: false );
		}
	}

	internal static Dictionary<string, Entry> Read( Stream file )
	{
		using var reader = new BinaryReader( file, Encoding.UTF8, leaveOpen: true );
		if ( file.Length < 20 ) throw new InvalidDataException( "Missing UMD footer." );
		file.Position = file.Length - 20;
		uint signature = reader.ReadUInt32();
		int start = reader.ReadInt32();
		if ( signature != 0x9FE3C5A3 || start < 0 || start >= file.Length - 20 ||
			reader.ReadInt32() != file.Length || reader.ReadInt32() != 1 )
			throw new InvalidDataException( "Unsupported UMD footer." );

		file.Position = start;
		int count = reader.ReadIndex();
		if ( count < 0 || count > (file.Length - 20 - file.Position) / 13 )
			throw new InvalidDataException( "Invalid UMD directory size." );

		var packages = new Dictionary<string, Entry>( StringComparer.OrdinalIgnoreCase );
		for ( int i = 0; i < count; i++ )
		{
			string path = reader.ReadName().Replace( '\\', '/' );
			int offset = reader.ReadInt32();
			int length = reader.ReadInt32();
			reader.ReadUInt32(); // File flags

			if ( offset < 0 || length < 0 || offset > start - length || file.Position > file.Length - 20 )
				throw new InvalidDataException( "Invalid UMD file range." );

			if ( !path.EndsWith( ".usx", StringComparison.OrdinalIgnoreCase ) &&
				!path.EndsWith( ".utx", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( length is < 40 or > 67108864 ) continue;
			long next = file.Position;
			file.Position = offset + 4;
			bool supported = UnrealPackage.SupportsChaosTheory( reader.ReadUInt16(), reader.ReadUInt16() );
			file.Position = next;
			if ( !supported ) continue;

			var name = path[(path.LastIndexOf( '/' ) + 1)..].ToLowerInvariant();
			packages.Add( name, new Entry( name[..^4], offset, length ) );
		}

		return packages;
	}
}
