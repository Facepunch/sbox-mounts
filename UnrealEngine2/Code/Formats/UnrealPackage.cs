using System;
using System.IO;

namespace UnrealEngine2.Formats;

internal enum PackageFormat { Postal2, ChaosTheory }

internal sealed class UnrealPackage
{
	internal readonly record struct ObjectRef( int Name, int Outer );
	readonly record struct Import( ObjectRef Object, int ClassName );
	internal readonly record struct Export( ObjectRef Object, int Class, int Super, int Offset, int Size, uint Flags );

	public string[] Names { get; }
	readonly Import[] imports;
	public Export[] Exports { get; }

	// Retail UE2 packages can retain the source text associated with a class.
	public string ClassText( Stream stream, Export export )
	{
		using var header = new ExportReader( stream, this, export );
		header.ReadIndex(); // Super field
		header.ReadIndex(); // Next field
		int id = header.ReadIndex();
		if ( id <= 0 || id > Exports.Length || ClassName( Exports[id - 1] ) != "TextBuffer" ) return null;
		using var text = new ExportReader( stream, this, Exports[id - 1] );
		while ( text.ReadTag( out var tag ) ) stream.Position = tag.End;
		text.Skip( 8 ); // Editor cursor and scroll position
		return text.ReadText( text.End - stream.Position );
	}

	// Some UMD texture packages retain older cooker build numbers in the
	// version slot. These variants share the retail map's directory format.
	internal static bool SupportsChaosTheory( int version, int licensee ) => (version, licensee) switch
	{
		(100, 99 or 100 or 101 or 117 or 120 or 121 or 122 or 124 ) => true,
		(383, 100 ) or (429, 117 ) or (442, 118 ) or (444 or 448, 119 ) or (451 or 455 or 457 or 466 or 483, 120 ) => true,
		_ => false
	};

	// Only the object directory is read at mount time. Export data can be opened independently.
	public UnrealPackage( Stream stream, PackageFormat format = PackageFormat.Postal2 )
	{
		using var reader = new BinaryReader( stream, System.Text.Encoding.UTF8, leaveOpen: true );
		if ( reader.ReadUInt32() != 0x9E2A83C1 ) throw new InvalidDataException( "Invalid Unreal package signature." );
		var version = reader.ReadUInt16();
		var licensee = reader.ReadUInt16();
		bool chaosTheory = format == PackageFormat.ChaosTheory;
		if ( chaosTheory ? !SupportsChaosTheory( version, licensee ) : version != 118 || licensee != 2 )
			throw new InvalidDataException( $"Unsupported Unreal package version {version}/{licensee}." );

		reader.ReadUInt32();
		if ( chaosTheory ) reader.ReadUInt32(); // Additional package flags.
		long packageLength = stream.Length;
		var names = Table( 6 );
		var exports = Table( 12 );
		var importTable = Table( 7 );

		stream.Position = names.Offset;
		Names = new string[names.Count];
		for ( int i = 0; i < Names.Length; ++i )
		{
			Names[i] = chaosTheory ? reader.ReadText( 65536, includesTerminator: false ) : reader.ReadName();
			reader.ReadUInt32();
		}

		stream.Position = importTable.Offset;
		imports = new Import[importTable.Count];
		for ( int i = 0; i < imports.Length; ++i )
		{
			NameIndex(); // Class package.
			int className = NameIndex();
			int outer = reader.ReadInt32();
			imports[i] = new( new( NameIndex(), outer ), className );
		}

		stream.Position = exports.Offset;
		Exports = new Export[exports.Count];
		for ( int i = 0; i < Exports.Length; ++i )
		{
			int type = reader.ReadIndex();
			int super = reader.ReadIndex();
			int outer = reader.ReadInt32();
			int name = NameIndex();
			uint flags = reader.ReadUInt32();
			int size = reader.ReadIndex();
			int offset = size == 0 ? 0 : reader.ReadIndex();
			if ( size < 0 || offset < 0 || (long)offset + size > packageLength )
				throw new InvalidDataException( "Export extends outside its package." );
			Exports[i] = new( new( name, outer ), type, super, offset, size, flags );
		}

		(int Count, int Offset) Table( int minimumStride )
		{
			int count = reader.ReadInt32(), offset = reader.ReadInt32();
			if ( count < 0 || offset < 0 || offset + (long)count * minimumStride > packageLength )
				throw new InvalidDataException( "Invalid package directory." );
			return (count, offset);
		}

		int NameIndex()
		{
			int index = reader.ReadIndex();
			return (uint)index < Names.Length ? index : throw new InvalidDataException( "Invalid name reference." );
		}
	}

	ObjectRef Resolve( int index ) => index > 0 && index <= Exports.Length ? Exports[index - 1].Object
		: index < 0 && index >= -imports.Length ? imports[-index - 1].Object : throw new InvalidDataException( "Invalid object reference." );

	public string ClassName( Export export ) => export.Class == 0 ? "Class" : Names[Resolve( export.Class ).Name];

	public string ClassName( int reference ) => reference > 0 && reference <= Exports.Length ? ClassName( Exports[reference - 1] )
		: reference < 0 && reference >= -imports.Length ? Names[imports[-reference - 1].ClassName] : throw new InvalidDataException( "Invalid object reference." );

	// Imports already include the package in their outer chain.
	public string ObjectPath( int reference, string packageName ) =>
		ObjectPath( Resolve( reference ), reference > 0 ? packageName : null );

	public string ObjectPath( ObjectRef obj, string packageName = null )
	{
		string name = Names[obj.Name];
		if ( obj.Outer == 0 ) return packageName is null ? name : string.Concat( packageName, "/", name );
		obj = Resolve( obj.Outer );
		if ( packageName is null && obj.Outer == 0 ) return string.Concat( Names[obj.Name], "/", name );

		// Build nested paths from the leaf backwards without allocating each intermediate path.
		Span<char> buffer = stackalloc char[256];
		if ( name.Length > buffer.Length ) buffer = new char[name.Length];
		int start = buffer.Length - name.Length;
		name.AsSpan().CopyTo( buffer[start..] );
		for ( int depth = 0; ; depth++ )
		{
			if ( depth >= (long)imports.Length + Exports.Length ) throw new InvalidDataException( "Cyclic object outer." );
			var segment = Names[obj.Name];
			if ( start <= segment.Length )
			{
				var grown = new char[Math.Max( checked(buffer.Length * 2), checked(buffer.Length - start + segment.Length + 1) )];
				buffer[start..].CopyTo( grown.AsSpan( start + grown.Length - buffer.Length ) );
				start += grown.Length - buffer.Length;
				buffer = grown;
			}
			buffer[--start] = '/';
			start -= segment.Length;
			segment.AsSpan().CopyTo( buffer[start..] );
			if ( obj.Outer == 0 ) return packageName is null ? new string( buffer[start..] ) : string.Concat( packageName, "/", buffer[start..] );
			obj = Resolve( obj.Outer );
		}
	}
}
