using System;
using System.Buffers.Binary;

namespace Doom.Wad;

/// <summary>One vertical run of pixels in a patch column. Everything between posts is transparent.</summary>
public readonly record struct Post( int Top, int Offset, int Length );

/// <summary>
/// Doom's column-based graphic format, used for wall patches, sprites, menu and status bar art.
/// Each column is a list of posts (runs of pixels), so gaps are transparent. Decoded on first access.
/// </summary>
public sealed class Patch
{
	private byte[] _data;
	private Post[][] _columns;
	private Picture _picture;

	public Patch( Lump lump ) => Lump = lump;

	public Lump Lump { get; }

	public string Name => Lump.Name;

	public int Width { get { ReadHeader(); return _width; } }

	public int Height { get { ReadHeader(); return _height; } }

	/// <summary>Distance from the left edge to the origin. Sprites are centred on it.</summary>
	public int LeftOffset { get { ReadHeader(); return _left; } }

	/// <summary>Distance from the top edge to the origin. A sprite's origin sits on the floor.</summary>
	public int TopOffset { get { ReadHeader(); return _top; } }

	/// <summary>The posts of each column, in file order. Pixel data for a post is <see cref="PostPixels"/>.</summary>
	public IReadOnlyList<Post> Column( int x ) { Decode(); return _columns[x]; }

	public ReadOnlySpan<byte> PostPixels( Post post ) { Decode(); return _data.AsSpan( post.Offset, post.Length ); }

	public Picture Picture => _picture ??= ToPicture();

	public override string ToString() => Name;

	private int _width, _height, _left, _top;

	private void ReadHeader()
	{
		if ( _width != 0 ) return;
		if ( Lump.Size < 8 ) throw new InvalidDataException( $"Patch {Name} is too small." );
		Span<byte> header = stackalloc byte[8];
		Lump.Wad.ReadExactly( Lump.Offset, header );
		SetHeader( header );
	}

	private void SetHeader( ReadOnlySpan<byte> header )
	{
		int width = BinaryPrimitives.ReadInt16LittleEndian( header );
		int height = BinaryPrimitives.ReadInt16LittleEndian( header[2..] );
		if ( width <= 0 || height <= 0 || width > 4096 || height > 4096 || 8 + width * 4 > Lump.Size )
			throw new InvalidDataException( $"{Name} is not a valid patch." );
		_height = height;
		_left = BinaryPrimitives.ReadInt16LittleEndian( header[4..] );
		_top = BinaryPrimitives.ReadInt16LittleEndian( header[6..] );
		_width = width;
	}

	private void Decode()
	{
		if ( _columns is not null ) return;
		var data = Lump.ReadAllBytes();
		if ( data.Length < 8 ) throw new InvalidDataException( $"Patch {Name} is too small." );
		var span = data.AsSpan();
		if ( _width == 0 ) SetHeader( span );

		var columns = new Post[_width][];
		var posts = new List<Post>();

		for ( int x = 0; x < _width; x++ )
		{
			int pos = BinaryPrimitives.ReadInt32LittleEndian( span[(8 + x * 4)..] );
			int lastTop = -1;
			posts.Clear();

			// A column is a series of posts: top, length, padding, pixels, padding. 0xFF ends it.
			while ( true )
			{
				if ( pos < 8 || pos >= data.Length )
					throw new InvalidDataException( $"{Name}: column {x} runs outside the lump." );

				int top = data[pos];
				if ( top == 0xFF ) break;

				if ( pos + 3 > data.Length )
					throw new InvalidDataException( $"{Name}: column {x} is truncated." );

				// DeePsea "tall patch" rule: a top that doesn't advance is relative to the previous post.
				if ( top <= lastTop ) top += lastTop;
				lastTop = top;

				int length = data[pos + 1];
				int start = pos + 3;
				if ( start + length > data.Length )
					throw new InvalidDataException( $"{Name}: column {x} is truncated." );

				posts.Add( new Post( top, start, length ) );
				pos = start + length + 1;
			}

			columns[x] = posts.ToArray();
		}

		_data = data;
		_columns = columns;
	}

	internal void DrawColumn( int sourceX, int x, int offsetY, Picture destination )
	{
		Decode();
		foreach ( var post in _columns[sourceX] )
		{
			int top = offsetY + post.Top;
			// A clipped composite post keeps its source pixel and loses rows from its length.
			int start = Math.Max( top, 0 );
			int end = (int)Math.Min( (long)top + post.Length, destination.Height );
			int at = start * destination.Width + x;
			for ( int y = start; y < end; y++, at += destination.Width )
			{
				destination.Pixels[at] = _data[post.Offset + y - start];
				destination.Opaque[at] = true;
			}
		}
	}

	private Picture ToPicture()
	{
		Decode();
		var result = Picture.Masked( _width, _height );
		for ( int x = 0; x < result.Width; x++ ) DrawColumn( x, x, 0, result );
		return result;
	}
}
