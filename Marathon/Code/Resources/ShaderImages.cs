using Marathon.Formats;

namespace Marathon;

/// <summary>
/// Textures as numbers, for running shaders on them. The latest are kept, and the arrays of the others are used again: each
/// is over a megabyte, a map needs thousands, and only the garbage collector's rare full collections clean up arrays this large.
/// </summary>
internal sealed class ShaderImages( MarathonMount mount )
{
	/// <summary>How many that nobody uses are kept, and how many numbers there may be in spare arrays.</summary>
	const int Idle = 48, Spare = 64 << 20;
	int _spare;

	sealed class Entry
	{
		public DxilRunner.Image Image;
		public int Users;
	}

	readonly Dictionary<(uint Tag, int Largest), Entry> _images = new();
	readonly LinkedList<(uint, int)> _idle = new();
	readonly Dictionary<int, Stack<float[]>> _free = new();

	/// <summary>A material's textures by slot. Only to be used until it is disposed.</summary>
	public sealed class Set( MarathonMount mount, uint[] textures, int largest ) : IDisposable
	{
		readonly Dictionary<int, DxilRunner.Image> _held = new();

		public DxilRunner.Image Get( int slot )
		{
			if ( slot < 0 || slot >= textures.Length ) return null;
			if ( !_held.TryGetValue( slot, out var image ) ) _held[slot] = image = mount.Images.Take( textures[slot], largest );
			return image;
		}

		public void Dispose()
		{
			foreach ( var (slot, image) in _held ) if ( image is not null ) mount.Images.Release( textures[slot], largest );
			_held.Clear();
		}
	}

	/// <summary>A texture's mips from <paramref name="largest"/> pixels down. Null if it can't be read, and then it isn't to be released.</summary>
	DxilRunner.Image Take( uint tag, int largest )
	{
		var key = (tag, largest);
		lock ( _images )
			if ( Known( key ) is { } known ) return known;
		if ( Read( tag, largest ) is not { } image ) return null;
		lock ( _images )
		{
			if ( Known( key ) is { } other )
			{
				Reuse( image );
				return other;
			}
			_images[key] = new() { Image = image, Users = 1 };
			return image;
		}
	}

	DxilRunner.Image Known( (uint, int) key )
	{
		if ( !_images.TryGetValue( key, out var entry ) ) return null;
		if ( entry.Users++ == 0 ) _idle.Remove( key );
		return entry.Image;
	}

	void Release( uint tag, int largest )
	{
		lock ( _images )
		{
			if ( !_images.TryGetValue( (tag, largest), out var entry ) || --entry.Users > 0 ) return;
			_idle.AddLast( (tag, largest) );
			if ( _idle.Count <= Idle ) return;
			var oldest = _idle.First.Value;
			_idle.RemoveFirst();
			if ( _images.Remove( oldest, out var old ) ) Reuse( old.Image );
		}
	}

	void Reuse( DxilRunner.Image image )
	{
		foreach ( var mip in image.Mips ) GiveArray( mip );
	}

	float[] TakeArray( int length )
	{
		lock ( _images )
			if ( _free.TryGetValue( length, out var free ) && free.TryPop( out var array ) )
			{
				_spare -= length;
				return array;
			}
		return new float[length];
	}

	void GiveArray( float[] array )
	{
		lock ( _images )
		{
			if ( !_free.TryGetValue( array.Length, out var free ) ) _free[array.Length] = free = new();
			if ( _spare + array.Length > Spare ) return;
			_spare += array.Length;
			free.Push( array );
		}
	}

	DxilRunner.Image Read( uint tag, int largest )
	{
		if ( mount.TextureInfo( tag ) is not { } info ) return null;
		var (pieces, available) = mount.TextureParts( tag, info );
		var (count, _) = info.Covered( available );
		int mip = 0, skip = 0, size = 0;
		while ( mip < count - 1 && Math.Max( info.Width, info.Height ) >> mip > largest ) skip += info.MipSize( mip++ );
		for ( int m = mip; m < count; m++ ) size += info.MipSize( m );

		var data = System.Buffers.ArrayPool<byte>.Shared.Rent( size );
		var mips = new List<float[]>();
		try
		{
			using ( var stream = new TigerTextureStream( [], pieces, skip, size ) ) stream.ReadExactly( data, 0, size );
			for ( int m = mip, at = 0; m < count; at += info.MipSize( m++ ) )
			{
				int width = Math.Max( 1, info.Width >> m ), height = Math.Max( 1, info.Height >> m );
				var pixels = TakeArray( width * height * 4 );
				mips.Add( pixels );
				if ( BlockPixels.Decode( data.AsSpan( at, info.MipSize( m ) ), info.Format, width, height, pixels ) is not null ) continue;
				foreach ( var array in mips ) GiveArray( array );
				return null;
			}
		}
		finally { System.Buffers.ArrayPool<byte>.Shared.Return( data ); }
		return new DxilRunner.Image( Math.Max( 1, info.Width >> mip ), Math.Max( 1, info.Height >> mip ), mips.ToArray() );
	}

	/// <summary>Lets go of everything nobody uses, once a map is loaded: that can be hundreds of megabytes.</summary>
	public void Trim()
	{
		lock ( _images )
		{
			foreach ( var key in _idle ) _images.Remove( key );
			_idle.Clear();
			_free.Clear();
			_spare = 0;
		}
	}

	public void Clear()
	{
		lock ( _images )
		{
			_images.Clear();
			_idle.Clear();
			_free.Clear();
			_spare = 0;
		}
	}
}
