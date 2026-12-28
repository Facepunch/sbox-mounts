using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Prey.Audio;

/// <summary>
/// Decodes the game's sounds. They're Vorbis as Wwise packs it: without the usual headers, with code books that are
/// numbers in a list that everyone has, and with packets that leave out what can be told from those next to them. Any
/// thread.
/// </summary>
internal sealed class WwiseVorbis
{
	/// <summary>A code book: codes for numbers, and for some books the values those stand for.</summary>
	sealed class Book
	{
		const int Quick = 10;

		public int Dimensions, Entries;
		public float[] Values;

		// What begins with these bits, and how long that is. Longer ones go down a tree
		readonly int[] quick = new int[1 << Quick];
		readonly byte[] quickLength = new byte[1 << Quick];
		readonly List<int[]> tree = new() { new int[2] };

		public Book( BitReader b )
		{
			Dimensions = (int)b.Read( 4 );
			Entries = (int)b.Read( 14 );
			var lengths = new byte[Entries];
			if ( b.Read( 1 ) != 0 )
			{
				int length = (int)b.Read( 5 ) + 1;
				for ( int at = 0; at < Entries; length++ )
				{
					int count = (int)b.Read( Log( (uint)(Entries - at) ) );
					for ( int i = 0; i < count && at < Entries; i++ )
						lengths[at++] = (byte)length;
				}
			}
			else
			{
				int bits = (int)b.Read( 3 );
				bool sparse = b.Read( 1 ) != 0;
				for ( int i = 0; i < Entries; i++ )
				{
					if ( !sparse || b.Read( 1 ) != 0 )
						lengths[i] = (byte)(b.Read( bits ) + 1);
				}
			}

			Array.Fill( quick, -1 );
			SetCodes( lengths );
			if ( b.Read( 1 ) != 0 )
				ReadValues( b );
		}

		/// <summary>Each entry gets the lowest code of its length that isn't the beginning of another.</summary>
		void SetCodes( byte[] lengths )
		{
			var next = new uint[33];
			for ( int entry = 0; entry < lengths.Length; entry++ )
			{
				int length = lengths[entry];
				if ( length == 0 )
					continue;

				uint code = next[length];
				Add( entry, code, length );
				for ( int i = length; i > 0; i-- )
				{
					if ( (next[i] & 1) != 0 )
					{
						if ( i == 1 )
							next[1]++;
						else
							next[i] = next[i - 1] << 1;
						break;
					}
					next[i]++;
				}
				for ( int i = length + 1; i < 33 && next[i] >> 1 == code; i++ )
				{
					code = next[i];
					next[i] = next[i - 1] << 1;
				}
			}
		}

		void Add( int entry, uint code, int length )
		{
			int node = 0;
			uint reversed = 0;
			for ( int i = 0; i < length; i++ )
			{
				int bit = (int)(code >> (length - 1 - i)) & 1;
				reversed |= (uint)bit << i;
				if ( i == length - 1 )
				{
					// Entries are below zero, so that they're not taken for further branches
					tree[node][bit] = ~entry;
				}
				else
				{
					if ( tree[node][bit] <= 0 )
					{
						tree.Add( new int[2] );
						tree[node][bit] = tree.Count - 1;
					}
					node = tree[node][bit];
				}
			}

			if ( length > Quick )
				return;
			for ( uint at = reversed; at < 1 << Quick; at += 1u << length )
			{
				quick[at] = entry;
				quickLength[at] = (byte)length;
			}
		}

		void ReadValues( BitReader b )
		{
			float least = Unpack( b.Read( 32 ) ), step = Unpack( b.Read( 32 ) );
			int bits = (int)b.Read( 4 ) + 1;
			bool along = b.Read( 1 ) != 0;
			int count = 1;
			while ( Power( count + 1, Dimensions ) <= Entries )
				count++;
			var numbers = new uint[count];
			for ( int i = 0; i < count; i++ )
				numbers[i] = b.Read( bits );

			Values = new float[Entries * Dimensions];
			for ( int entry = 0; entry < Entries; entry++ )
			{
				float last = 0;
				int rest = entry;
				for ( int d = 0; d < Dimensions; d++ )
				{
					float value = numbers[rest % count] * step + least + last;
					Values[entry * Dimensions + d] = value;
					if ( along )
						last = value;
					rest /= count;
				}
			}
		}

		static long Power( long x, int n )
		{
			long result = 1;
			for ( int i = 0; i < n && result < 1L << 40; i++ )
				result *= x;
			return result;
		}

		static float Unpack( uint x )
			=> (float)((x & 0x80000000) != 0 ? -(double)(x & 0x1fffff) : x & 0x1fffff) * MathF.Pow( 2, (int)((x & 0x7fe00000) >> 21) - 788 );

		public int Decode( BitReader b )
		{
			uint ahead = b.Peek( Quick );
			int length = quickLength[ahead];
			if ( length > 0 )
			{
				b.Skip( length );
				return b.Ended ? -1 : quick[ahead];
			}

			for ( int node = 0; ; )
			{
				node = tree[node][b.Read( 1 )];
				if ( b.Ended || node == 0 )
					return -1;
				if ( node < 0 )
					return ~node;
			}
		}
	}

	/// <summary>The rough shape of a spectrum, as a line through points.</summary>
	sealed class Floor
	{
		readonly int[] classOf, dimensions, subclasses, master, xs, sorted, before, after, ys, final;
		readonly int[][] books;
		readonly bool[] kept;
		readonly int multiplier, range;

		public Floor( BitReader b )
		{
			classOf = new int[b.Read( 5 )];
			for ( int i = 0; i < classOf.Length; i++ )
				classOf[i] = (int)b.Read( 4 );
			int classes = classOf.DefaultIfEmpty( -1 ).Max() + 1;
			(dimensions, subclasses, master, books) = (new int[classes], new int[classes], new int[classes], new int[classes][]);
			for ( int c = 0; c < classes; c++ )
			{
				dimensions[c] = (int)b.Read( 3 ) + 1;
				subclasses[c] = (int)b.Read( 2 );
				if ( subclasses[c] > 0 )
					master[c] = (int)b.Read( 8 );
				books[c] = new int[1 << subclasses[c]];
				for ( int i = 0; i < books[c].Length; i++ )
					books[c][i] = (int)b.Read( 8 ) - 1;
			}

			multiplier = (int)b.Read( 2 ) + 1;
			range = multiplier switch { 1 => 256, 2 => 128, 3 => 86, _ => 64 };
			int bits = (int)b.Read( 4 );
			var points = new List<int> { 0, 1 << bits };
			foreach ( int c in classOf )
				for ( int i = 0; i < dimensions[c]; i++ )
					points.Add( (int)b.Read( bits ) );

			xs = points.ToArray();
			sorted = Enumerable.Range( 0, xs.Length ).OrderBy( i => xs[i] ).ToArray();
			(before, after, ys, final, kept) = (new int[xs.Length], new int[xs.Length], new int[xs.Length], new int[xs.Length], new bool[xs.Length]);
			for ( int i = 2; i < xs.Length; i++ )
			{
				(before[i], after[i]) = (0, 1);
				for ( int j = 0; j < i; j++ )
				{
					if ( xs[j] < xs[i] && xs[j] > xs[before[i]] )
						before[i] = j;
					if ( xs[j] > xs[i] && xs[j] < xs[after[i]] )
						after[i] = j;
				}
			}
		}

		/// <summary>Reads the points, for <see cref="Apply"/>. False when there's nothing to hear.</summary>
		public bool Read( BitReader b, Book[] all, int[] points )
		{
			if ( b.Read( 1 ) == 0 )
				return false;
			int bits = Log( (uint)range - 1 ), at = 2;
			points[0] = (int)b.Read( bits );
			points[1] = (int)b.Read( bits );
			foreach ( int c in classOf )
			{
				int which = subclasses[c] > 0 ? all[master[c]].Decode( b ) : 0;
				for ( int i = 0; i < dimensions[c]; i++ )
				{
					int book = books[c][which & (1 << subclasses[c]) - 1];
					which >>= subclasses[c];
					points[at++] = book >= 0 ? all[book].Decode( b ) : 0;
				}
			}
			return !b.Ended;
		}

		public int Points => xs.Length;

		public void Apply( int[] points, float[] spectrum, int size )
		{
			Array.Copy( points, ys, xs.Length );
			final[0] = ys[0];
			final[1] = ys[1];
			Array.Fill( kept, false );
			kept[0] = kept[1] = true;
			for ( int i = 2; i < xs.Length; i++ )
			{
				int low = before[i], high = after[i];
				int guess = PointOn( xs[low], final[low], xs[high], final[high], xs[i] );
				int above = range - guess, below = guess, room = Math.Min( above, below ) * 2, y = ys[i];
				if ( y == 0 )
				{
					final[i] = guess;
					continue;
				}
				kept[low] = kept[high] = kept[i] = true;
				final[i] = y >= room ? above > below ? y - below + guess : guess - y + above - 1 : (y & 1) != 0 ? guess - (y + 1) / 2 : guess + y / 2;
			}

			int x = 0, level = Math.Clamp( final[0] * multiplier, 0, 255 );
			for ( int i = 1; i < sorted.Length; i++ )
			{
				int point = sorted[i];
				if ( !kept[point] )
					continue;
				int to = Math.Clamp( final[point] * multiplier, 0, 255 );
				Line( x, level, xs[point], to, spectrum, size );
				(x, level) = (xs[point], to);
			}
			for ( ; x < size; x++ )
				spectrum[x] *= Levels[level];
		}

		static int PointOn( int x0, int y0, int x1, int y1, int x )
		{
			int off = Math.Abs( y1 - y0 ) * (x - x0) / (x1 - x0);
			return y1 < y0 ? y0 - off : y0 + off;
		}

		static void Line( int x0, int y0, int x1, int y1, float[] spectrum, int size )
		{
			int dy = y1 - y0, wide = x1 - x0, step = dy / wide, up = dy < 0 ? step - 1 : step + 1;
			int rest = Math.Abs( dy ) - Math.Abs( step ) * wide, error = 0, y = y0;
			for ( int x = x0; x < Math.Min( x1, size ); x++ )
			{
				if ( x > x0 )
				{
					error += rest;
					if ( error >= wide )
					{
						error -= wide;
						y += up;
					}
					else
					{
						y += step;
					}
				}
				spectrum[x] *= Levels[y];
			}
		}

		static readonly float[] Levels = Enumerable.Range( 0, 256 ).Select( i => MathF.Pow( 10, (i - 255) * 0.546875f / 20 ) ).ToArray();
	}

	/// <summary>The fine detail of a spectrum.</summary>
	sealed class Residue
	{
		readonly int type, begin, end, part, classes, classBook;
		readonly int[][] books;

		/// <summary>All channels are in one, by turns.</summary>
		public bool ByTurns => type == 2;

		public Residue( BitReader b )
		{
			type = (int)b.Read( 2 );
			begin = (int)b.Read( 24 );
			end = (int)b.Read( 24 );
			part = (int)b.Read( 24 ) + 1;
			classes = (int)b.Read( 6 ) + 1;
			classBook = (int)b.Read( 8 );
			var passes = new uint[classes];
			for ( int i = 0; i < classes; i++ )
			{
				passes[i] = b.Read( 3 );
				if ( b.Read( 1 ) != 0 )
					passes[i] |= b.Read( 5 ) << 3;
			}
			books = passes.Select( x => Enumerable.Range( 0, 8 ).Select( i => (x >> i & 1) != 0 ? (int)b.Read( 8 ) : -1 ).ToArray() ).ToArray();
		}

		public void Read( BitReader b, Book[] all, List<float[]> spectra, int size )
		{
			if ( spectra.Count == 0 )
				return;
			if ( type != 2 || spectra.Count == 1 )
			{
				ReadInto( b, all, spectra, size );
				return;
			}

			// All of them in one, by turns
			int count = spectra.Count;
			var mixed = new float[size * count];
			ReadInto( b, all, new List<float[]> { mixed }, mixed.Length );
			for ( int c = 0; c < count; c++ )
				for ( int i = 0; i < size; i++ )
					spectra[c][i] = mixed[i * count + c];
		}

		void ReadInto( BitReader b, Book[] all, List<float[]> spectra, int size )
		{
			int from = Math.Min( begin, size ), parts = (Math.Min( end, size ) - from) / part;
			var book = all[classBook];
			var found = spectra.Select( _ => new int[parts + book.Dimensions] ).ToArray();
			for ( int pass = 0; pass < 8; pass++ )
			{
				for ( int at = 0; at < parts; )
				{
					if ( pass == 0 )
					{
						foreach ( var kinds in found )
						{
							int all4 = book.Decode( b );
							if ( all4 < 0 )
								return;
							for ( int i = book.Dimensions - 1; i >= 0; i-- )
							{
								kinds[at + i] = all4 % classes;
								all4 /= classes;
							}
						}
					}
					for ( int i = 0; i < book.Dimensions && at < parts; i++, at++ )
					{
						for ( int s = 0; s < spectra.Count; s++ )
						{
							int which = books[found[s][at]][pass];
							if ( which >= 0 && !ReadPart( b, all[which], spectra[s], from + at * part ) )
								return;
						}
					}
				}
			}
		}

		bool ReadPart( BitReader b, Book book, float[] to, int at )
		{
			int wide = book.Dimensions, count = part / wide;
			for ( int i = 0; i < count; i++ )
			{
				int entry = book.Decode( b );
				if ( entry < 0 )
					return false;
				for ( int d = 0; d < wide; d++ )
					to[type == 0 ? at + i + d * count : at + i * wide + d] += book.Values[entry * wide + d];
			}
			return true;
		}
	}

	/// <summary>Turns a spectrum into sound: an inverse MDCT, by way of an FFT of a quarter the size.</summary>
	sealed class Transform
	{
		readonly int size, quarter;
		readonly float[] turnRe, turnIm, stepRe, stepIm, re, im;
		readonly int[] order;

		/// <summary>How it fades in, over half of its size.</summary>
		public readonly float[] Fade;

		public Transform( int size )
		{
			this.size = size;
			quarter = size / 4;
			(turnRe, turnIm, re, im, order) = (new float[quarter], new float[quarter], new float[quarter], new float[quarter], new int[quarter]);
			(stepRe, stepIm) = (new float[quarter / 2], new float[quarter / 2]);
			int bits = Log( (uint)quarter ) - 1;
			for ( int i = 0; i < quarter; i++ )
			{
				double angle = 2 * Math.PI * (i + 0.125) / size;
				turnRe[i] = (float)Math.Cos( angle );
				turnIm[i] = (float)Math.Sin( angle );
				for ( int j = 0; j < bits; j++ )
					order[i] |= (i >> j & 1) << (bits - 1 - j);
			}
			for ( int i = 0; i < quarter / 2; i++ )
			{
				stepRe[i] = (float)Math.Cos( 2 * Math.PI * i / quarter );
				stepIm[i] = (float)Math.Sin( 2 * Math.PI * i / quarter );
			}
			Fade = Enumerable.Range( 0, size / 2 ).Select( i =>
			{
				double x = Math.Sin( (i + 0.5) / size * Math.PI );
				return (float)Math.Sin( Math.PI / 2 * x * x );
			} ).ToArray();
		}

		public void Inverse( float[] spectrum, float[] sound )
		{
			int half = size / 2;
			for ( int i = 0; i < quarter; i++ )
			{
				float a = spectrum[2 * i], c = -spectrum[half - 1 - 2 * i];
				int to = order[i];
				re[to] = a * turnRe[i] - c * turnIm[i];
				im[to] = a * turnIm[i] + c * turnRe[i];
			}

			for ( int wide = 2; wide <= quarter; wide *= 2 )
			{
				int middle = wide / 2, step = quarter / wide;
				for ( int from = 0; from < quarter; from += wide )
				{
					for ( int i = 0; i < middle; i++ )
					{
						float wr = stepRe[i * step], wi = stepIm[i * step];
						int p = from + i, q = p + middle;
						float r = re[q] * wr - im[q] * wi, m = re[q] * wi + im[q] * wr;
						(re[q], im[q]) = (re[p] - r, im[p] - m);
						re[p] += r;
						im[p] += m;
					}
				}
			}

			// The two middle quarters come straight out of it, and the outer ones mirror them
			for ( int i = 0; i < quarter; i++ )
			{
				float r = re[i] * turnRe[i] - im[i] * turnIm[i], m = re[i] * turnIm[i] + im[i] * turnRe[i];
				sound[quarter + 2 * i] = -m;
				sound[quarter + half - 1 - 2 * i] = -r;
			}
			for ( int i = 0; i < quarter; i++ )
			{
				sound[i] = -sound[half - 1 - i];
				sound[size - 1 - i] = sound[half + i];
			}
		}
	}

	/// <summary>Reads bits, lowest first.</summary>
	sealed class BitReader( byte[] data, int at, int end )
	{
		ulong ahead;
		int have;

		/// <summary>There was less than what was asked for.</summary>
		public bool Ended { get; private set; }

		void Fill()
		{
			while ( have <= 56 && at < end )
			{
				ahead |= (ulong)data[at++] << have;
				have += 8;
			}
		}

		public uint Peek( int count )
		{
			if ( have < count )
				Fill();
			return (uint)(ahead & (1UL << count) - 1);
		}

		public void Skip( int count )
		{
			if ( count > have )
			{
				Ended = true;
				(ahead, have) = (0, 0);
				return;
			}
			ahead >>= count;
			have -= count;
		}

		public uint Read( int count )
		{
			uint value = Peek( count );
			Skip( count );
			return Ended ? 0 : value;
		}
	}

	static int Log( uint x )
	{
		int bits = 0;
		for ( ; x != 0; x >>= 1 )
			bits++;
		return bits;
	}

	sealed record Mapping( (int Magnitude, int Angle)[] Pairs, int[] PartOf, (int Floor, int Residue)[] Parts );

	static readonly byte[] library = Convert.FromBase64String( WwiseCodebooks.Base64 );

	static Book OpenBook( int number )
	{
		int table = BinaryPrimitives.ReadInt32LittleEndian( library.AsSpan( library.Length - 4 ) );
		if ( table + number * 4 + 8 > library.Length )
			throw new InvalidDataException( $"There's no code book {number}" );
		int start = BinaryPrimitives.ReadInt32LittleEndian( library.AsSpan( table + number * 4 ) );
		return new Book( new BitReader( library, start, table ) );
	}

	/// <summary>A sound as numbers, all of its channels in one.</summary>
	public sealed record Sound( int Rate, short[] Samples )
	{
		public float Length => (float)Samples.Length / Rate;
	}

	public static Sound Decode( byte[] file )
	{
		if ( file.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian( file ) != 0x46464952 )
			throw new InvalidDataException( "Not a sound" );

		int format = -1, data = -1, dataSize = 0;
		for ( int at = 12; at + 8 <= file.Length; )
		{
			uint tag = BinaryPrimitives.ReadUInt32LittleEndian( file.AsSpan( at ) );
			int size = BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( at + 4 ) );
			if ( size < 0 )
				break;
			if ( tag == 0x20746d66 && size == 0x42 )
				format = at + 8;
			if ( tag == 0x61746164 )
				(data, dataSize) = (at + 8, Math.Min( size, file.Length - at - 8 ));
			at += 8 + size + (size & 1);
		}
		if ( format < 0 || data < 0 || BinaryPrimitives.ReadUInt16LittleEndian( file.AsSpan( format ) ) != 0xFFFF )
			throw new InvalidDataException( "Not packed the way the game's sounds are" );

		int U32( int at ) => BinaryPrimitives.ReadInt32LittleEndian( file.AsSpan( format + at ) );
		int channels = file[format + 2], rate = U32( 4 ), total = U32( 0x18 );
		bool plain = U32( 0x1C ) is 0x4A or 0x4B or 0x69 or 0x70;
		int setup = data + U32( 0x28 ), packets = data + U32( 0x2C ), last = data + dataSize;
		int[] sizes = { 1 << file[format + 0x40], 1 << file[format + 0x41] };
		if ( channels is < 1 or > 8 || total <= 0 || total > rate * 1200L )
			throw new InvalidDataException( "Not a sound that makes sense" );

		var b = new BitReader( file, setup + 2, packets );
		var books = new Book[b.Read( 8 ) + 1];
		for ( int i = 0; i < books.Length; i++ )
			books[i] = OpenBook( (int)b.Read( 10 ) );
		var floors = new Floor[b.Read( 6 ) + 1];
		for ( int i = 0; i < floors.Length; i++ )
			floors[i] = new Floor( b );
		var residues = new Residue[b.Read( 6 ) + 1];
		for ( int i = 0; i < residues.Length; i++ )
			residues[i] = new Residue( b );

		var mappings = new Mapping[b.Read( 6 ) + 1];
		for ( int i = 0; i < mappings.Length; i++ )
		{
			int parts = b.Read( 1 ) != 0 ? (int)b.Read( 4 ) + 1 : 1, bits = Log( (uint)channels - 1 );
			var pairs = new (int, int)[b.Read( 1 ) != 0 ? (int)b.Read( 8 ) + 1 : 0];
			for ( int j = 0; j < pairs.Length; j++ )
				pairs[j] = ((int)b.Read( bits ), (int)b.Read( bits ));
			b.Read( 2 );
			var partOf = new int[channels];
			for ( int c = 0; c < channels && parts > 1; c++ )
				partOf[c] = (int)b.Read( 4 );
			var uses = new (int, int)[parts];
			for ( int j = 0; j < parts; j++ )
			{
				b.Read( 8 );
				uses[j] = ((int)b.Read( 8 ), (int)b.Read( 8 ));
			}
			mappings[i] = new Mapping( pairs, partOf, uses );
		}

		var modes = new (int Long, int Mapping)[b.Read( 6 ) + 1];
		for ( int i = 0; i < modes.Length; i++ )
			modes[i] = ((int)b.Read( 1 ), (int)b.Read( 8 ));
		int modeBits = Log( (uint)modes.Length - 1 );

		var transforms = sizes.Select( x => new Transform( x ) ).ToArray();
		var mix = new float[total];
		var spectra = Enumerable.Range( 0, channels ).Select( _ => new float[sizes[1] / 2] ).ToArray();
		var points = Enumerable.Range( 0, channels ).Select( _ => new int[floors.Max( x => x.Points )] ).ToArray();
		var used = new bool[channels];
		var wanted = new bool[channels];
		// All channels are one from here on, so they're turned into sound together
		float[] sum = new float[sizes[1] / 2], sound = new float[sizes[1]], before = new float[sizes[1]];
		int sizeBefore = 0;
		long written = 0;

		for ( int at = packets; at + 2 <= last && written < total; )
		{
			int length = BinaryPrimitives.ReadUInt16LittleEndian( file.AsSpan( at ) );
			at += 2;
			if ( at + length > last )
				break;
			b = new BitReader( file, at, at + length );
			at += length;

			if ( plain )
				b.Read( 1 );
			var (isLong, mapped) = modes[Math.Min( (int)b.Read( modeBits ), modes.Length - 1 )];
			if ( plain && isLong != 0 )
				b.Read( 2 );
			int size = sizes[isLong], half = size / 2;
			var mapping = mappings[mapped];

			for ( int c = 0; c < channels; c++ )
			{
				Array.Clear( spectra[c], 0, half );
				used[c] = wanted[c] = floors[mapping.Parts[mapping.PartOf[c]].Floor].Read( b, books, points[c] );
			}
			foreach ( var (magnitude, angle) in mapping.Pairs )
				wanted[magnitude] = wanted[angle] = wanted[magnitude] || wanted[angle];
			for ( int part = 0; part < mapping.Parts.Length; part++ )
			{
				var those = Enumerable.Range( 0, channels ).Where( c => mapping.PartOf[c] == part ).ToArray();
				// Those by turns are there for all channels or for none
				var into = those.Where( c => wanted[c] ).Select( c => spectra[c] ).ToList();
				if ( into.Count > 0 && residues[mapping.Parts[part].Residue].ByTurns )
					into = those.Select( c => spectra[c] ).ToList();
				residues[mapping.Parts[part].Residue].Read( b, books, into, half );
			}

			for ( int i = mapping.Pairs.Length - 1; i >= 0; i-- )
			{
				float[] magnitudes = spectra[mapping.Pairs[i].Magnitude], angles = spectra[mapping.Pairs[i].Angle];
				for ( int j = 0; j < half; j++ )
				{
					float m = magnitudes[j], a = angles[j];
					if ( m > 0 )
						(magnitudes[j], angles[j]) = a > 0 ? (m, m - a) : (m + a, m);
					else
						(magnitudes[j], angles[j]) = a > 0 ? (m, m + a) : (m - a, m);
				}
			}

			Array.Clear( sum, 0, half );
			for ( int c = 0; c < channels; c++ )
			{
				if ( !used[c] )
					continue;
				floors[mapping.Parts[mapping.PartOf[c]].Floor].Apply( points[c], spectra[c], half );
				for ( int j = 0; j < half; j++ )
					sum[j] += spectra[c][j] / channels;
			}
			var transform = transforms[isLong];
			transform.Inverse( sum, sound );

			// From the middle of the one before to the middle of this one. They fade over as long as the shorter one takes
			if ( sizeBefore > 0 )
			{
				int fade = Math.Min( size, sizeBefore ) / 2, count = sizeBefore / 4 + size / 4, shift = size / 4 - sizeBefore / 4, begins = sizeBefore / 4 - fade / 2;
				var shape = transforms[Math.Min( size, sizeBefore ) == sizes[0] ? 0 : 1].Fade;
				for ( int j = 0; j < count && written < total; j++ )
				{
					float value;
					if ( j < begins )
						value = before[sizeBefore / 2 + j];
					else if ( j >= begins + fade )
						value = sound[j + shift];
					else
						value = before[sizeBefore / 2 + j] * shape[fade - 1 - (j - begins)] + sound[j + shift] * shape[j - begins];
					mix[written++] = value;
				}
			}
			(before, sound, sizeBefore) = (sound, before, size);
		}

		var samples = new short[total];
		for ( int i = 0; i < total; i++ )
			samples[i] = (short)Math.Clamp( mix[i] * 32767, short.MinValue, short.MaxValue );
		return new Sound( rate, samples );
	}
}
