using System;
using System.IO;
using System.Text;

namespace GoldSrc;

public class WadHeader
{
	public string Magic;
	public int LumpCount;
	public int DirectoryOffset;
}

public class WadLump
{
	public int Offset;
	public int DiskSize;
	public int Size;
	public char Type;
	public char Compression;
	public short Padding;
	public string Name;
}

public class Wad
{
	public WadHeader Header { get; private set; }
	public List<WadLump> Lumps { get; private set; } = [];

	private Func<Stream> open;

	public void LoadWadFile( BaseFileSystem fileSystem, string filePath ) =>
		LoadWadFile( () => fileSystem.OpenRead( filePath ) );

	public void LoadWadData( byte[] data ) => LoadWadFile( () => new MemoryStream( data, writable: false ) );

	private void LoadWadFile( Func<Stream> open )
	{
		this.open = open;
		try
		{
			using var reader = new BinaryReader( open(), Encoding.ASCII );
			ReadWad( reader );
		}
		catch ( Exception ex )
		{
			Log.Trace( $"Error loading WAD file: {ex.Message}" );
		}
	}

	private void ReadWad( BinaryReader reader )
	{
		Header = new WadHeader
		{
			Magic = new string( reader.ReadChars( 4 ) ),
			LumpCount = reader.ReadInt32(),
			DirectoryOffset = reader.ReadInt32()
		};

		if ( Header.Magic != "WAD3" )
		{
			throw new Exception( "Invalid WAD file: Not a WAD3 format." );
		}

		reader.BaseStream.Seek( Header.DirectoryOffset, SeekOrigin.Begin );
		LoadDirectory( reader, Header, open );
	}

	internal void LoadDirectory( BinaryReader reader, WadHeader header, Func<Stream> open )
	{
		this.open = open;
		Header = header;
		if ( header.LumpCount < 0 || header.LumpCount > (reader.BaseStream.Length - reader.BaseStream.Position) / 32 )
			throw new InvalidDataException( "Invalid WAD directory size." );

		Lumps.EnsureCapacity( header.LumpCount );
		Span<byte> name = stackalloc byte[16];
		for ( int i = 0; i < Header.LumpCount; i++ )
		{
			var lump = new WadLump
			{
				Offset = reader.ReadInt32(),
				DiskSize = reader.ReadInt32(),
				Size = reader.ReadInt32(),
				Type = (char)reader.ReadByte(),
				Compression = (char)reader.ReadByte(),
				Padding = reader.ReadInt16(),
			};
			reader.BaseStream.ReadExactly( name );
			int end = name.IndexOf( (byte)0 );
			lump.Name = Encoding.ASCII.GetString( end < 0 ? name : name[..end] );
			Lumps.Add( lump );
		}
	}

	public byte[] GetLumpData( string lumpName )
	{
		var lump = Lumps.Find( l => l.Name.Equals( lumpName, StringComparison.OrdinalIgnoreCase ) );
		if ( lump == null )
		{
			Log.Trace( $"Lump '{lumpName}' not found." );
			return null;
		}

		return ReadLump( lump );
	}

	/// <summary>
	/// Like <see cref="GetLumpData"/>, but returns null quietly when the lump isn't in this WAD.
	/// Maps reference several WADs, so a miss is expected rather than exceptional.
	/// </summary>
	public byte[] GetLumpDataOrDefault( string lumpName )
	{
		var lump = Lumps.Find( l => l.Name.Equals( lumpName, StringComparison.OrdinalIgnoreCase ) );
		return lump is null ? null : ReadLump( lump );
	}

	internal Bsp.BspTexture ReadTexture( string name )
	{
		var lump = Lumps.Find( l => l.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );
		if ( lump is null ) return null;
		try
		{
			using var reader = new BinaryReader( open() );
			return Bsp.MipTex.Read( reader, lump.Offset, open, (long)lump.Offset + lump.DiskSize );
		}
		catch ( IOException )
		{
			return null;
		}
	}

	private byte[] ReadLump( WadLump lump )
	{
		try
		{
			using BinaryReader fileReader = new BinaryReader( open() );
			fileReader.BaseStream.Seek( lump.Offset, SeekOrigin.Begin );
			return fileReader.ReadBytes( lump.DiskSize );
		}
		catch ( Exception ex )
		{
			Log.Trace( $"Error reading lump data: {ex.Message}" );
			return null;
		}
	}
}
