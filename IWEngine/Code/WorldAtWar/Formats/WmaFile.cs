using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace IWEngine.WorldAtWar.Formats;

/// <summary>
/// Reads recordings that are packed as Windows Media Audio 2, which the game has its longer ones in. Only what those use
/// is here: frames that run on from one packet to the next, blocks of any size, and noise instead of the highest pitches
/// where there are few bits.
/// </summary>
public static class WmaFile
{
	public const int Kind = 0x161;
	const int LeastRate = 22050, MostRate = 48000;

	/// <summary>Whether this can read a recording that begins like this.</summary>
	public static bool CanRead( ReadOnlySpan<byte> head )
	{
		if ( head.Length < 36 || !head[..4].SequenceEqual( "RIFF"u8 ) || !head[8..12].SequenceEqual( "XWMA"u8 ) || BitConverter.ToUInt16( head[20..] ) != Kind ) return false;
		int channels = BitConverter.ToUInt16( head[22..] ), rate = BitConverter.ToInt32( head[24..] );
		return channels is 1 or 2 && rate is >= LeastRate and <= MostRate && BitConverter.ToUInt16( head[32..] ) > 8;
	}

	public static Wave Read( ReadOnlySpan<byte> file )
	{
		if ( !CanRead( file ) ) throw new InvalidDataException( "Unknown kind of WMA" );
		int channels = BitConverter.ToUInt16( file[22..] ), rate = BitConverter.ToInt32( file[24..] ), packet = BitConverter.ToUInt16( file[32..] );
		ReadOnlySpan<byte> data = default;
		int length = 0;
		for ( int at = 12; at + 8 <= file.Length; )
		{
			var name = file.Slice( at, 4 );
			int size = (int)Math.Min( BitConverter.ToUInt32( file[(at + 4)..] ), (uint)(file.Length - at - 8) );
			// How much there is once it's unpacked, after every packet
			if ( name.SequenceEqual( "dpds"u8 ) && size >= 4 ) length = BitConverter.ToInt32( file[(at + 8 + size / 4 * 4 - 4)..] ) / (channels * 2);
			else if ( name.SequenceEqual( "data"u8 ) ) data = file.Slice( at + 8, size );
			at += 8 + size;
		}
		return new( channels, rate, new WmaDecoder( channels, rate, packet ).Decode( data, length ) );
	}
}

/// <summary>Turns the packets of one recording into numbers.</summary>
sealed class WmaDecoder
{
	const int LeastBlock = 7, HeadBits = 8, FirstScale = 36, NoStep = 60, ScaleRange = 60, MostScale = 95;
	/// <summary>Up to where people hear a difference, for groups that the tables don't have.</summary>
	static int[] Edges => [100, 200, 300, 400, 510, 630, 770, 920, 1080, 1270, 1480, 1720, 2000, 2320, 2700, 3150, 3700, 4400, 5300, 6400, 7700, 9500, 12000, 15500, 24500];

	readonly int _channels, _packet, _frameBits, _frame, _sizes, _sizeBits, _offsetBits;
	readonly int[][] _groups;
	readonly int[] _ends;
	readonly Spectrum[] _spectra;
	readonly float[][] _windows;
	readonly CodeTree _plain, _side, _scale;

	readonly float[][] _scales, _values, _sound;
	readonly float[] _loudest = [1, 1], _block;
	readonly int[] _scaleSize = [0, 0];
	readonly bool[] _coded = new bool[2];
	int _before, _now, _next, _done;
	bool _fresh = true;

	public WmaDecoder( int channels, int rate, int packet )
	{
		(_channels, _packet) = (channels, packet);
		_frameBits = rate <= 22050 ? 10 : 11;
		_frame = 1 << _frameBits;
		// Files say that all of them have the same number of bits, but a packet always is about eight frames
		float speed = (float)packet * rate / _frame, share = speed / (channels * rate), felt = channels == 2 ? share * 1.6f : share;
		_sizes = Math.Min( speed / channels >= 32000 ? 5 : 3, _frameBits - LeastBlock ) + 1;
		_sizeBits = BitOperations.Log2( (uint)(_sizes - 1) ) + 1;
		_offsetBits = BitOperations.Log2( (uint)(share * _frame / 8 + 0.5f) ) + 2;
		_groups = new int[_sizes][];
		_ends = new int[_sizes];
		_spectra = new Spectrum[_sizes];
		_windows = new float[_sizes][];
		for ( int i = 0; i < _sizes; i++ )
		{
			int length = _frame >> i;
			_groups[i] = GroupsOf( rate, _frameBits - LeastBlock - i, length );
			_ends[i] = (_frame - _frame * 9 / 100) >> i;
			_spectra[i] = new( length );
			_windows[i] = new float[length];
			for ( int k = 0; k < length; k++ ) _windows[i][k] = MathF.Sin( (k + 0.5f) * MathF.PI / (2 * length) );
		}
		_plain = rate < 32000 || felt >= 1.16f ? new( WmaTables.PlainCodes, WmaTables.PlainBits, WmaTables.PlainRuns )
			: felt < 0.72f ? new( WmaTables.LowCodes, WmaTables.LowBits, WmaTables.LowRuns ) : new( WmaTables.MiddleCodes, WmaTables.MiddleBits, WmaTables.MiddleRuns );
		_hisses = felt < (rate >= 44100 ? 0.61f : 1.16f);
		if ( _hisses ) PrepareNoise( rate, rate >= 44100 ? 0.4f : felt >= 0.72f ? 0.7f : 0.6f );
		_side = new( WmaTables.SideCodes, WmaTables.SideBits, WmaTables.SideRuns );
		_scale = new( WmaTables.ScaleCodes, WmaTables.ScaleBits );
		float[][] each( int size ) => [new float[size], new float[size]];
		(_scales, _values, _sound) = (each( _frame ), each( _frame ), each( _frame * 2 ));
		_block = new float[_frame * 2];
		_before = _now = _next = _frameBits;
	}

	/// <summary>How loud the noise is that's under everything, and how much there is of it before it starts over.</summary>
	const float Hiss = 0.02f;
	const int HissLength = 8192, NoGain = int.MinValue;

	readonly bool _hisses;
	/// <summary>Where the pitches begin that can be just noise, and how many there are in each of their groups.</summary>
	int[] _highStarts;
	int[][] _highGroups;
	float[] _hiss;
	CodeTree _noise;
	int _hissAt;
	/// <summary>How loud the noise in each of those groups is, if it's nothing else.</summary>
	readonly int[][] _gains = [new int[32], new int[32]];

	/// <param name="part">Up to which part of all pitches there's always more than noise.</param>
	void PrepareNoise( int rate, float part )
	{
		_highStarts = new int[_sizes];
		_highGroups = new int[_sizes][];
		for ( int i = 0; i < _sizes; i++ )
		{
			_highStarts[i] = (int)((_frame >> i) * part + 0.5f);
			var groups = new List<int>();
			int at = 0;
			foreach ( int count in _groups[i] )
			{
				int start = Math.Max( at, _highStarts[i] ), end = Math.Min( at += count, _ends[i] );
				if ( end > start ) groups.Add( end - start );
			}
			_highGroups[i] = [.. groups];
		}
		_hiss = new float[HissLength];
		uint seed = 1;
		for ( int i = 0; i < _hiss.Length; i++ )
		{
			seed = seed * 314159 + 1;
			_hiss[i] = (int)seed / 2147483648f * MathF.Sqrt( 3 ) * Hiss;
		}
		_noise = CodeTree.InOrder( WmaTables.NoiseSteps, WmaTables.NoiseBits );
	}

	float NextHiss() => _hiss[_hissAt++ & (HissLength - 1)];

	/// <summary>Which groups are noise, and how loud.</summary>
	void ReadGains( ref BitReader bits, int size )
	{
		for ( int i = 0; i < _channels; i++ )
			for ( int k = 0; _coded[i] && k < _highGroups[size].Length; k++ ) _gains[i][k] = bits.Read( 1 ) == 1 ? 0 : NoGain;
		for ( int i = 0; i < _channels; i++ )
		{
			int gain = NoGain;
			for ( int k = 0; _coded[i] && k < _highGroups[size].Length; k++ )
				if ( _gains[i][k] != NoGain ) _gains[i][k] = gain = gain == NoGain ? bits.Read( 7 ) - 19 : gain + _noise.Read( ref bits ) - 18;
		}
	}

	/// <summary>Put noise under what a block has, and in place of what it left out.</summary>
	void AddNoise( int channel, int size, float power )
	{
		var (values, scales, groups) = (_values[channel], _scales[channel], _highGroups[size]);
		int length = _frame >> size, start = _highStarts[size], from = _scaleSize[channel];
		float ScaleAt( int at ) => scales[at << size >> from];
		// What's there was packed without gaps, so go from the end
		var packed = values.AsSpan( 0, length ).ToArray();
		int next = start;
		for ( int i = 0; i < start; i++ ) values[i] = (packed[i] + NextHiss()) * ScaleAt( i ) * power;
		float last = 0;
		for ( int k = 0, at = start; k < groups.Length; at += groups[k++] ) if ( _gains[channel][k] != NoGain ) last = Strength( at, groups[k] );
		int place = start;
		for ( int k = 0; k < groups.Length; k++ )
		{
			bool only = _gains[channel][k] != NoGain;
			float loud = only ? MathF.Sqrt( Strength( place, groups[k] ) / last ) * MathF.Pow( 10, _gains[channel][k] * 0.05f ) / (_loudest[channel] * Hiss) / (length / 2) : power;
			for ( int i = 0; i < groups[k]; i++, place++ ) values[place] = (only ? NextHiss() : packed[next++] + NextHiss()) * ScaleAt( place ) * loud;
		}
		float edge = ScaleAt( place - 1 ) * power;
		for ( ; place < length; place++ ) values[place] = NextHiss() * edge;

		float Strength( int at, int count )
		{
			float sum = 0;
			for ( int i = 0; i < count; i++ ) sum += ScaleAt( at + i ) * ScaleAt( at + i );
			return sum / count;
		}
	}

	static int[] GroupsOf( int rate, int size, int length )
	{
		if ( size < 3 ) return Array.ConvertAll( (rate >= 44100 ? WmaTables.Groups44100 : rate >= 32000 ? WmaTables.Groups32000 : WmaTables.Groups22050)[size], x => (int)x );
		var groups = new List<int>();
		int last = 0;
		foreach ( int edge in Edges )
		{
			int end = Math.Min( length, (int)((length * 2L * edge + rate * 2) / (4 * rate)) * 4 );
			if ( end > last ) groups.Add( end - last );
			last = Math.Max( last, end );
			if ( end >= length ) break;
		}
		return [.. groups];
	}

	/// <param name="length">How many numbers for each channel should come out, or 0 when nobody knows.</param>
	public byte[] Decode( ReadOnlySpan<byte> data, int length )
	{
		var result = new List<short>( Math.Max( length, _frame ) * _channels );
		// A frame that began in the packets before
		var rest = new byte[_packet * 3];
		int restSize = 0, restAt = 0;
		for ( int at = 0; at + _packet <= data.Length; at += _packet )
		{
			var packet = data.Slice( at, _packet ).ToArray();
			var bits = new BitReader( packet, 0 );
			bits.Read( HeadBits - 4 );
			int starts = bits.Read( 4 ), offset = bits.Read( _offsetBits + 3 );
			if ( restSize > 0 )
			{
				if ( restSize + (offset + 7) / 8 > rest.Length ) throw new InvalidDataException( "A frame of WMA doesn't end" );
				for ( int left = offset; left > 0; left -= 8 ) rest[restSize++] = left >= 8 ? (byte)bits.Read( 8 ) : (byte)(bits.Read( left ) << (8 - left));
				DecodeFrame( new( rest, restAt ), result );
				restSize = 0;
			}
			else bits.Skip( offset );
			_fresh = true;
			for ( int i = 1; i < starts; i++ ) bits = DecodeFrame( bits, result );
			if ( starts == 0 ) continue;
			int from = bits.At / 8;
			restAt = bits.At % 8;
			restSize = _packet - from;
			Array.Clear( rest );
			Array.Copy( packet, from, rest, 0, restSize );
		}
		// The last one often isn't whole
		if ( restSize > 0 )
			try { DecodeFrame( new( rest, restAt ), result ); }
			catch ( InvalidDataException ) { }
		TakeSound( result );

		// It takes two frames to get going, which Windows leaves out too
		int skip = Math.Min( _frame * 2 * _channels, result.Count ), count = length > 0 ? length * _channels : result.Count - skip;
		var sound = new byte[count * 2];
		for ( int i = 0; i < count && skip + i < result.Count; i++ ) BitConverter.TryWriteBytes( sound.AsSpan( i * 2 ), result[skip + i] );
		return sound;
	}

	BitReader DecodeFrame( BitReader bits, List<short> result )
	{
		for ( _done = 0; _done < _frame; ) DecodeBlock( ref bits );
		TakeSound( result );
		return bits;
	}

	/// <summary>The first half is ready, and the other still needs what comes next.</summary>
	void TakeSound( List<short> result )
	{
		for ( int i = 0; i < _frame; i++ )
			for ( int channel = 0; channel < _channels; channel++ ) result.Add( (short)Math.Clamp( MathF.Round( _sound[channel][i] ), short.MinValue, short.MaxValue ) );
		for ( int channel = 0; channel < _channels; channel++ )
		{
			Array.Copy( _sound[channel], _frame, _sound[channel], 0, _frame );
			Array.Clear( _sound[channel], _frame, _frame );
		}
	}

	int ReadSize( ref BitReader bits )
	{
		int size = bits.Read( _sizeBits );
		return size < _sizes ? _frameBits - size : throw new InvalidDataException( "Unknown size of a WMA block" );
	}

	void DecodeBlock( ref BitReader bits )
	{
		if ( _fresh ) (_before, _now) = (ReadSize( ref bits ), ReadSize( ref bits ));
		else (_before, _now) = (_now, _next);
		_fresh = false;
		_next = ReadSize( ref bits );
		int length = 1 << _now, size = _frameBits - _now;
		if ( _done + length > _frame ) throw new InvalidDataException( "Too much in a frame of WMA" );

		bool shared = _channels == 2 && bits.Read( 1 ) == 1, any = false;
		for ( int i = 0; i < _channels; i++ ) any |= _coded[i] = bits.Read( 1 ) == 1;
		if ( any )
		{
			int gain = 1, step;
			do gain += step = bits.Read( 7 );
			while ( step == 127 );
			if ( _hisses ) ReadGains( ref bits, size );
			if ( size == 0 || bits.Read( 1 ) == 1 )
				for ( int i = 0; i < _channels; i++ )
					if ( _coded[i] ) ReadScales( ref bits, i, size, length );
			for ( int i = 0; i < _channels; i++ )
				if ( _coded[i] ) ReadValues( ref bits, i, size, gain, i == 1 && shared ? _side : _plain );
			if ( shared && _coded[1] )
			{
				if ( !_coded[0] ) Array.Clear( _values[0] );
				_coded[0] = true;
				for ( int i = 0; i < length; i++ ) (_values[0][i], _values[1][i]) = (_values[0][i] + _values[1][i], _values[0][i] - _values[1][i]);
			}
		}
		for ( int i = 0; i < _channels; i++ )
		{
			// The other channel is the same as the first then
			if ( _coded[i] ) _spectra[size].ToSound( _values[i], _block );
			else if ( !(shared && i == 1) ) Array.Clear( _block );
			Blend( _sound[i], (_frame - length) / 2 + _done, length );
		}
		_done += length;
	}

	/// <summary>How loud each group of pitches can be.</summary>
	void ReadScales( ref BitReader bits, int channel, int size, int length )
	{
		var scales = _scales[channel];
		int at = 0, scale = FirstScale;
		_loudest[channel] = 0;
		foreach ( int count in _groups[size] )
		{
			scale += _scale.Read( ref bits ) - NoStep;
			if ( scale < -ScaleRange || scale > MostScale ) throw new InvalidDataException( "A group of WMA is too loud" );
			float value = MathF.Pow( 10, scale / 16f );
			_loudest[channel] = MathF.Max( _loudest[channel], value );
			Array.Fill( scales, value, at, Math.Min( count, length - at ) );
			at += count;
		}
		_scaleSize[channel] = size;
	}

	void ReadValues( ref BitReader bits, int channel, int size, int gain, CodeTree tree )
	{
		var (values, scales) = (_values[channel], _scales[channel]);
		Array.Clear( values );
		int end = _ends[size], from = _scaleSize[channel], wide = gain < 15 ? 13 : gain < 32 ? 12 : gain < 40 ? 11 : gain < 45 ? 10 : 9;
		float power = MathF.Pow( 10, gain * 0.05f ) / _loudest[channel] / (_frame >> size >> 1);
		if ( _hisses ) for ( int i = 0; i < _highGroups[size].Length; i++ ) if ( _gains[channel][i] != NoGain ) end -= _highGroups[size][i];
		for ( int at = 0; at < end; at++ )
		{
			int code = tree.Read( ref bits ), value;
			if ( code == 1 ) break;
			if ( code == 0 )
			{
				value = bits.Read( wide );
				at += bits.Read( _frameBits );
			}
			else
			{
				value = tree.Levels[code];
				at += tree.Runs[code];
			}
			bool minus = bits.Read( 1 ) == 0;
			if ( at >= end ) throw new InvalidDataException( "Too many pitches in WMA" );
			values[at] = (minus ? -value : value) * (_hisses ? 1 : scales[at << size >> from] * power);
		}
		if ( _hisses ) AddNoise( channel, size, power );
	}

	/// <summary>Add a block to the ones around it. Each fades in while the one before fades out.</summary>
	void Blend( float[] sound, int at, int length )
	{
		int rise = Math.Min( length, 1 << _before ), edge = (length - rise) / 2;
		var window = _windows[_frameBits - Math.Min( _now, _before )];
		for ( int i = 0; i < rise; i++ ) sound[at + edge + i] += _block[edge + i] * window[i];
		for ( int i = edge + rise; i < length; i++ ) sound[at + i] = _block[i];

		int fall = Math.Min( length, 1 << _next );
		edge = (length - fall) / 2;
		window = _windows[_frameBits - Math.Min( _now, _next )];
		at += length;
		for ( int i = 0; i < edge; i++ ) sound[at + i] = _block[length + i];
		for ( int i = 0; i < fall; i++ ) sound[at + edge + i] = _block[length + edge + i] * window[fall - 1 - i];
		for ( int i = edge + fall; i < length; i++ ) sound[at + i] = 0;
	}
}

/// <summary>Takes numbers of any size out of bytes, the highest bits first.</summary>
struct BitReader
{
	readonly byte[] _data;
	int _at;

	public BitReader( byte[] data, int at ) => (_data, _at) = (data, at);

	public readonly int At => _at;

	public void Skip( int count ) => _at += count;

	public int Read( int count )
	{
		int value = Peek( count );
		if ( _at + count > _data.Length * 8 ) throw new InvalidDataException( "WMA ends too soon" );
		_at += count;
		return value;
	}

	/// <summary>What comes next, up to 24 bits, with zeros after the end.</summary>
	public readonly int Peek( int count )
	{
		int index = _at >> 3;
		uint value = 0;
		if ( index + 4 <= _data.Length ) value = BinaryPrimitives.ReadUInt32BigEndian( _data.AsSpan( index ) );
		else for ( int i = 0; i < 4; i++ ) value = value << 8 | (index + i < _data.Length ? _data[index + i] : 0u);
		return count == 0 ? 0 : (int)(value << (_at & 7) >> (32 - count));
	}

	public int ReadOne()
	{
		int index = _at >> 3;
		if ( index >= _data.Length ) throw new InvalidDataException( "WMA ends too soon" );
		return _data[index] >> (7 - (_at++ & 7)) & 1;
	}
}

/// <summary>Finds out which code comes next, where common ones have fewer bits.</summary>
sealed class CodeTree
{
	const int QuickBits = 9;
	readonly List<(int Zero, int One)> _nodes = [(0, 0)];
	/// <summary>Where every start of this many bits leads, and how many of them that takes.</summary>
	(int Node, int Bits)[] _quick;
	/// <summary>What the codes stand for: so many silent pitches, and then one this loud.</summary>
	public int[] Runs { get; }
	public int[] Levels { get; }

	public CodeTree( uint[] codes, byte[] bits, ushort[] runs = null )
	{
		for ( int i = 0; i < codes.Length; i++ ) Add( codes[i], bits[i], i );
		if ( runs is null ) return;
		(Runs, Levels) = (new int[codes.Length], new int[codes.Length]);
		// The first two are for something else
		int at = 2;
		for ( int level = 0; level < runs.Length; level++ )
			for ( int run = 0; run < runs[level] && at < codes.Length; run++ ) (Runs[at], Levels[at++]) = (run, level + 1);
	}

	/// <summary>A tree whose codes simply follow each other.</summary>
	public static CodeTree InOrder( byte[] numbers, byte[] bits )
	{
		var codes = new uint[bits.Length];
		uint next = 0;
		for ( int i = 0; i < bits.Length; i++ )
		{
			codes[i] = next >> (32 - bits[i]);
			next += 1u << (32 - bits[i]);
		}
		var tree = new CodeTree( [], [] );
		for ( int i = 0; i < bits.Length; i++ ) tree.Add( codes[i], bits[i], numbers[i] );
		return tree;
	}

	void Add( uint code, int bits, int number )
	{
		int node = 0;
		for ( int i = bits - 1; i >= 0; i-- )
		{
			bool one = (code >> i & 1) == 1;
			int next = one ? _nodes[node].One : _nodes[node].Zero;
			if ( next == 0 )
			{
				// Ends are below zero
				next = i == 0 ? -1 - number : _nodes.Count;
				if ( i > 0 ) _nodes.Add( (0, 0) );
				_nodes[node] = one ? (_nodes[node].Zero, next) : (next, _nodes[node].One);
			}
			node = next;
		}
	}

	public int Read( ref BitReader bits )
	{
		_quick ??= Shortcuts();
		var (node, taken) = _quick[bits.Peek( QuickBits )];
		bits.Skip( taken );
		while ( node > 0 )
		{
			node = bits.ReadOne() == 1 ? _nodes[node].One : _nodes[node].Zero;
			if ( node == 0 ) break;
		}
		return node < 0 ? -1 - node : throw new InvalidDataException( "Unknown code in WMA" );
	}

	(int, int)[] Shortcuts()
	{
		var quick = new (int, int)[1 << QuickBits];
		for ( int i = 0; i < quick.Length; i++ )
		{
			int node = 0, taken = 0;
			do node = (i >> (QuickBits - 1 - taken++) & 1) == 1 ? _nodes[node].One : _nodes[node].Zero;
			while ( node > 0 && taken < QuickBits );
			quick[i] = (node, taken);
		}
		return quick;
	}
}

/// <summary>Turns how loud each pitch is into sound, twice as long as there are pitches.</summary>
sealed class Spectrum
{
	readonly int _length, _half;
	readonly float[] _turnRe, _turnIm, _stepRe, _stepIm, _re, _im, _wave;
	readonly int[] _order;

	public Spectrum( int length )
	{
		(_length, _half) = (length, length / 2);
		(_turnRe, _turnIm, _stepRe, _stepIm, _re, _im, _wave, _order) = (new float[_half], new float[_half], new float[_half / 2], new float[_half / 2], new float[_half], new float[_half], new float[length], new int[_half]);
		int bits = BitOperations.Log2( (uint)_half );
		for ( int i = 0; i < _half; i++ )
		{
			double turn = -Math.PI * (8 * i + 1) / (8 * length);
			(_turnRe[i], _turnIm[i]) = ((float)Math.Cos( turn ), (float)Math.Sin( turn ));
			for ( int k = 0; k < bits; k++ ) if ( (i >> k & 1) == 1 ) _order[i] |= 1 << (bits - 1 - k);
			if ( i < _half / 2 ) (_stepRe[i], _stepIm[i]) = ((float)Math.Cos( -2 * Math.PI * i / _half ), (float)Math.Sin( -2 * Math.PI * i / _half ));
		}
	}

	public void ToSound( float[] pitches, float[] sound )
	{
		for ( int i = 0; i < _half; i++ )
		{
			float a = pitches[2 * i], b = pitches[_length - 1 - 2 * i];
			_re[_order[i]] = a * _turnRe[i] - b * _turnIm[i];
			_im[_order[i]] = a * _turnIm[i] + b * _turnRe[i];
		}
		for ( int size = 2; size <= _half; size *= 2 )
			for ( int start = 0, step = _half / size; start < _half; start += size )
				for ( int k = 0; k < size / 2; k++ )
				{
					int low = start + k, high = low + size / 2;
					float re = _re[high] * _stepRe[k * step] - _im[high] * _stepIm[k * step], im = _re[high] * _stepIm[k * step] + _im[high] * _stepRe[k * step];
					(_re[high], _im[high]) = (_re[low] - re, _im[low] - im);
					_re[low] += re;
					_im[low] += im;
				}
		for ( int i = 0; i < _half; i++ )
		{
			_wave[2 * i] = _re[i] * _turnRe[i] - _im[i] * _turnIm[i];
			_wave[_length - 1 - 2 * i] = -(_re[i] * _turnIm[i] + _im[i] * _turnRe[i]);
		}
		// The rest of it only mirrors that
		for ( int i = 0; i < _half; i++ )
		{
			sound[i] = -_wave[_half + i];
			sound[_half + i] = _wave[_length - 1 - i];
			sound[_length + i] = _wave[_half - 1 - i];
			sound[_length + _half + i] = _wave[i];
		}
	}
}
