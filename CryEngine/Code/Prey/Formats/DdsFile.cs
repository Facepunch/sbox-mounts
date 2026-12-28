using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace Prey.Formats;

/// <summary>
/// One of the game's textures. The file itself only has the smallest sizes; each larger one is a file of its own, with a
/// number after the name that goes up with the size. How smooth a surface is sits beside its normals, in files that end
/// in an "a".
/// </summary>
internal sealed class DdsFile
{
	/// <summary>How the pixels are packed, by DirectX's numbers.</summary>
	public enum Packing { Bc1 = 71, Bc3 = 77, Bc4 = 80, Bc5 = 83, Bc5Signed = 84, Bgra = 87, Bc7 = 98 }

	public readonly record struct Mip( int Width, int Height, byte[] Data );

	public Packing Format { get; private init; }

	/// <summary>Largest first.</summary>
	public List<Mip> Mips { get; } = new();

	const int Header = 148;

	/// <summary>Pictures for screens are in the older kind of file, which ends its header sooner and names its packing in letters.</summary>
	const int OldHeader = 128;

	/// <summary>The texture no larger than asked, or null if it isn't there or isn't one that can be read.</summary>
	public static DdsFile Read( Func<string, byte[]> read, string path, int maxSize )
	{
		if ( read( path ) is not { Length: >= Header } small || BinaryPrimitives.ReadUInt32LittleEndian( small ) != 0x20534444 )
			return null;
		int Field( int at ) => BinaryPrimitives.ReadInt32LittleEndian( small.AsSpan( at, 4 ) );
		int packing = Field( 128 );
		// The same packing has a number for colours and one for anything else
		var format = packing switch
		{
			71 or 72 => Packing.Bc1,
			77 or 78 => Packing.Bc3,
			80 or 81 => Packing.Bc4,
			83 => Packing.Bc5,
			84 => Packing.Bc5Signed,
			98 or 99 => Packing.Bc7,
			_ => (Packing)0,
		};
		int start = Header;
		if ( Field( 84 ) switch { 0x31545844 => Packing.Bc1, 0x35545844 => Packing.Bc3, 0 when Field( 88 ) == 32 && Field( 92 ) == 0xFF0000 => Packing.Bgra, _ => (Packing)0 } is var old and not 0 )
			(format, start) = (old, OldHeader);
		if ( format == 0 )
			return null;

		var texture = new DdsFile { Format = format };
		texture.Fill( read, path, "", small, start, Field( 16 ), Field( 12 ), Math.Max( Field( 28 ), 1 ), maxSize );
		return texture.Mips.Count == 0 ? null : texture;
	}

	/// <summary>How smooth the surface is that has these normals, or null.</summary>
	public static DdsFile ReadGloss( Func<string, byte[]> read, string path, int maxSize )
	{
		// It has the same header, short of its first four bytes
		if ( read( path ) is not { Length: >= Header } normals || read( path + ".a" ) is not { Length: > Header - 4 } small )
			return null;
		int Field( int at ) => BinaryPrimitives.ReadInt32LittleEndian( normals.AsSpan( at, 4 ) );
		var texture = new DdsFile { Format = Packing.Bc4 };
		texture.Fill( read, path, "a", small, Header - 4, Field( 16 ), Field( 12 ), Math.Max( Field( 28 ), 1 ), maxSize );
		return texture.Mips.Count == 0 ? null : texture;
	}

	void Fill( Func<string, byte[]> read, string path, string ending, byte[] small, int start, int width, int height, int count, int maxSize )
	{
		// How many of the smallest fit in the first file
		int inside = 0, used = 0;
		for ( int i = count - 1; i >= 0; i-- )
		{
			int size = SizeOf( Math.Max( width >> i, 1 ), Math.Max( height >> i, 1 ) );
			if ( start + used + size > small.Length )
				break;
			used += size;
			inside++;
		}

		int apart = count - inside, at = start;
		for ( int i = 0; i < count; i++ )
		{
			int w = Math.Max( width >> i, 1 ), h = Math.Max( height >> i, 1 ), size = SizeOf( w, h );
			byte[] data;
			if ( i < apart )
			{
				if ( Math.Max( w, h ) > maxSize )
					continue;
				data = read( $"{path}.{apart - i}{ending}" );
				if ( data is null || data.Length < size )
				{
					// Without it, only the smaller ones are left
					Mips.Clear();
					continue;
				}
				if ( data.Length > size )
					data = data.AsSpan( 0, size ).ToArray();
			}
			else
			{
				data = small.AsSpan( at, size ).ToArray();
				at += size;
			}
			Mips.Add( new Mip( w, h, data ) );
		}
	}

	int SizeOf( int width, int height ) => Format == Packing.Bgra ? width * height * 4 : Math.Max( (width + 3) / 4, 1 ) * Math.Max( (height + 3) / 4, 1 ) * (Format is Packing.Bc1 or Packing.Bc4 ? 8 : 16);
}
