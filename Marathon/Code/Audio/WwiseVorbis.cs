using System.Text;

namespace Marathon.Audio;

/// <summary>
/// Converts a Wwise Vorbis WEM (RIFF/WAVE, format tag 0xFFFF) back into a standard Ogg Vorbis
/// stream, following the method of hcs64's ww2ogg (BSD licence): Wwise strips the Vorbis
/// headers and codebooks and trims each packet's header bits, so the identification, comment and
/// setup headers are rebuilt from the WEM's fmt chunk, its compact setup packet and the standard
/// aoTuV 6.03 codebook library (see <see cref="VorbisCodebooks"/>), and each audio packet gets its
/// packet-type and window bits back. Handles the modern layout (fmt chunk of 0x42 bytes with the
/// vorb data inside it), which is what Marathon uses.
/// </summary>
public static class WwiseVorbis
{
	public static byte[] ToOgg( byte[] wem, byte[] codebookLibrary )
	{
		if ( wem.Length < 12 || Encoding.ASCII.GetString( wem, 0, 4 ) != "RIFF" || Encoding.ASCII.GetString( wem, 8, 4 ) != "WAVE" )
			throw new InvalidDataException( "not a RIFF/WAVE file" );

		int fmt = -1, fmtSize = 0, data = -1, dataSize = 0;
		for ( int o = 12; o + 8 <= wem.Length; )
		{
			string id = Encoding.ASCII.GetString( wem, o, 4 );
			int size = BitConverter.ToInt32( wem, o + 4 );
			if ( id == "fmt " ) { fmt = o + 8; fmtSize = size; }
			else if ( id == "data" ) { data = o + 8; dataSize = Math.Min( size, wem.Length - data ); }
			o += 8 + size + (size & 1);
		}
		if ( fmt < 0 || data < 0 ) throw new InvalidDataException( "missing fmt or data chunk" );
		if ( BitConverter.ToUInt16( wem, fmt ) != 0xFFFF ) throw new InvalidDataException( "not Wwise Vorbis" );
		if ( fmtSize != 0x42 ) throw new InvalidDataException( $"unsupported fmt size 0x{fmtSize:X}" );

		int channels = BitConverter.ToUInt16( wem, fmt + 2 );
		uint rate = BitConverter.ToUInt32( wem, fmt + 4 );
		uint avgBytes = BitConverter.ToUInt32( wem, fmt + 8 );

		int vorb = fmt + 0x18; // vorb size 0x2A
		uint sampleCount = BitConverter.ToUInt32( wem, vorb );
		uint modSignal = BitConverter.ToUInt32( wem, vorb + 4 );
		bool modPackets = modSignal != 0x4A && modSignal != 0x4B && modSignal != 0x69 && modSignal != 0x70;
		int setupOffset = BitConverter.ToInt32( wem, vorb + 0x10 );
		int firstAudioOffset = BitConverter.ToInt32( wem, vorb + 0x14 );
		int bs0 = wem[vorb + 0x28], bs1 = wem[vorb + 0x29];

		var ogg = new OggWriter();

		// Identification header.
		var w = new BitWriter();
		w.Write( 1, 8 ); WriteVorbis( w );
		w.Write( 0, 32 ); w.Write( (uint)channels, 8 ); w.Write( rate, 32 );
		w.Write( 0, 32 ); w.Write( avgBytes * 8, 32 ); w.Write( 0, 32 );
		w.Write( (uint)bs0, 4 ); w.Write( (uint)bs1, 4 ); w.Write( 1, 1 );
		ogg.WritePacket( w.ToArray(), 0, true );

		// Comment header.
		w = new BitWriter();
		w.Write( 3, 8 ); WriteVorbis( w );
		var vendor = Encoding.ASCII.GetBytes( "Marathon mount (Wwise Vorbis rebuild after ww2ogg)" );
		w.Write( (uint)vendor.Length, 32 ); foreach ( var b in vendor ) w.Write( b, 8 );
		w.Write( 0, 32 ); w.Write( 1, 1 );
		ogg.WritePacket( w.ToArray(), 0 );

		// Setup header, rebuilt from the compact one.
		int setupStart = data + setupOffset;
		int setupSize = BitConverter.ToUInt16( wem, setupStart );
		var r = new BitReader( wem, setupStart + 2, setupSize );
		w = new BitWriter();
		w.Write( 5, 8 ); WriteVorbis( w );
		var modeBlockflag = RebuildSetup( r, w, channels, codebookLibrary );
		ogg.WritePacket( w.ToArray(), 0 );
		int modeBits = ILog( (uint)modeBlockflag.Length - 1 );

		// Audio packets: u16 size, then payload.
		int end = data + dataSize;
		int offset = data + firstAudioOffset;
		bool prevBlockflag = false;
		int prevBlock = 0;
		ulong granule = 0;
		while ( offset + 2 <= end )
		{
			int size = BitConverter.ToUInt16( wem, offset );
			int payload = offset + 2;
			int next = payload + size;
			if ( next > end || size == 0 ) break;

			var pw = new BitWriter();
			int mode;
			if ( modPackets )
			{
				var first = new BitReader( wem, payload, size );
				mode = (int)first.Read( modeBits );
				uint remainder = first.Read( 8 - modeBits );
				pw.Write( 0, 1 ); // packet type: audio
				pw.Write( (uint)mode, modeBits );
				if ( modeBlockflag[mode] )
				{
					bool nextBlockflag = false;
					if ( next + 2 <= end )
					{
						int nextSize = BitConverter.ToUInt16( wem, next );
						if ( nextSize > 0 && next + 2 + nextSize <= end )
						{
							var nr = new BitReader( wem, next + 2, nextSize );
							int nextMode = (int)nr.Read( modeBits );
							if ( nextMode < modeBlockflag.Length ) nextBlockflag = modeBlockflag[nextMode];
						}
					}
					pw.Write( prevBlockflag ? 1u : 0u, 1 );
					pw.Write( nextBlockflag ? 1u : 0u, 1 );
				}
				pw.Write( remainder, 8 - modeBits );
				prevBlockflag = modeBlockflag[mode];
			}
			else
			{
				var first = new BitReader( wem, payload, size );
				first.Read( 1 );
				mode = (int)first.Read( modeBits );
				pw.Write( wem[payload], 8 );
			}
			for ( int i = 1; i < size; i++ ) pw.Write( wem[payload + i], 8 );

			// Granule position: samples finished after this packet.
			int block = mode < modeBlockflag.Length && modeBlockflag[mode] ? 1 << bs1 : 1 << bs0;
			if ( prevBlock != 0 ) granule += (ulong)(prevBlock / 4 + block / 4);
			prevBlock = block;

			bool last = next + 2 > end;
			ulong pos = last ? Math.Min( granule, sampleCount ) : Math.Min( granule, sampleCount );
			ogg.WritePacket( pw.ToArray(), pos, false, last );
			offset = next;
		}
		ogg.FinishIfOpen( Math.Min( granule, sampleCount ) );
		return ogg.ToArray();
	}

	static void WriteVorbis( BitWriter w ) { foreach ( var c in "vorbis" ) w.Write( c, 8 ); }

	static int ILog( uint v ) { int r = 0; while ( v != 0 ) { r++; v >>= 1; } return r; }

	static bool[] RebuildSetup( BitReader r, BitWriter w, int channels, byte[] lib )
	{
		int codebookCount = (int)r.Read( 8 ) + 1;
		w.Write( (uint)codebookCount - 1, 8 );
		for ( int i = 0; i < codebookCount; i++ )
			RebuildCodebook( (int)r.Read( 10 ), lib, w );

		// Time domain transforms (placeholder).
		w.Write( 0, 6 ); w.Write( 0, 16 );

		// Floors.
		int floorCount = (int)Copy( r, w, 6 ) + 1;
		for ( int i = 0; i < floorCount; i++ )
		{
			w.Write( 1, 16 ); // floor type 1
			int partitions = (int)Copy( r, w, 5 );
			var partitionClass = new int[partitions];
			int maxClass = -1;
			for ( int j = 0; j < partitions; j++ ) { partitionClass[j] = (int)Copy( r, w, 4 ); maxClass = Math.Max( maxClass, partitionClass[j] ); }
			var classDims = new int[maxClass + 1];
			for ( int j = 0; j <= maxClass; j++ )
			{
				classDims[j] = (int)Copy( r, w, 3 ) + 1;
				int subclasses = (int)Copy( r, w, 2 );
				if ( subclasses != 0 ) Copy( r, w, 8 );
				for ( int k = 0; k < (1 << subclasses); k++ ) Copy( r, w, 8 );
			}
			Copy( r, w, 2 );
			int rangeBits = (int)Copy( r, w, 4 );
			for ( int j = 0; j < partitions; j++ )
				for ( int k = 0; k < classDims[partitionClass[j]]; k++ ) Copy( r, w, rangeBits );
		}

		// Residues.
		int residueCount = (int)Copy( r, w, 6 ) + 1;
		for ( int i = 0; i < residueCount; i++ )
		{
			uint type = r.Read( 2 );
			w.Write( type, 16 );
			Copy( r, w, 24 ); Copy( r, w, 24 ); Copy( r, w, 24 );
			int classifications = (int)Copy( r, w, 6 ) + 1;
			Copy( r, w, 8 );
			var cascade = new uint[classifications];
			for ( int j = 0; j < classifications; j++ )
			{
				uint low = Copy( r, w, 3 );
				uint flag = Copy( r, w, 1 );
				uint high = flag != 0 ? Copy( r, w, 5 ) : 0;
				cascade[j] = high * 8 + low;
			}
			for ( int j = 0; j < classifications; j++ )
				for ( int k = 0; k < 8; k++ )
					if ( (cascade[j] & (1u << k)) != 0 ) Copy( r, w, 8 );
		}

		// Mappings.
		int mappingCount = (int)Copy( r, w, 6 ) + 1;
		for ( int i = 0; i < mappingCount; i++ )
		{
			w.Write( 0, 16 ); // mapping type 0
			int submaps = 1;
			if ( Copy( r, w, 1 ) != 0 ) submaps = (int)Copy( r, w, 4 ) + 1;
			if ( Copy( r, w, 1 ) != 0 )
			{
				int steps = (int)Copy( r, w, 8 ) + 1;
				int bits = ILog( (uint)channels - 1 );
				for ( int j = 0; j < steps; j++ ) { Copy( r, w, bits ); Copy( r, w, bits ); }
			}
			Copy( r, w, 2 );
			if ( submaps > 1 ) for ( int j = 0; j < channels; j++ ) Copy( r, w, 4 );
			for ( int j = 0; j < submaps; j++ ) { Copy( r, w, 8 ); Copy( r, w, 8 ); Copy( r, w, 8 ); }
		}

		// Modes.
		int modeCount = (int)Copy( r, w, 6 ) + 1;
		var blockflag = new bool[modeCount];
		for ( int i = 0; i < modeCount; i++ )
		{
			blockflag[i] = Copy( r, w, 1 ) != 0;
			w.Write( 0, 16 ); w.Write( 0, 16 );
			Copy( r, w, 8 );
		}
		w.Write( 1, 1 ); // framing
		return blockflag;
	}

	static uint Copy( BitReader r, BitWriter w, int bits ) { uint v = r.Read( bits ); w.Write( v, bits ); return v; }

	/// <summary>Expands one packed codebook from the library into the standard Vorbis form.</summary>
	static void RebuildCodebook( int id, byte[] lib, BitWriter w )
	{
		int tableAt = BitConverter.ToInt32( lib, lib.Length - 4 );
		int count = (lib.Length - tableAt) / 4;
		if ( id < 0 || id >= count - 1 ) throw new InvalidDataException( $"codebook {id} not in library" );
		int start = BitConverter.ToInt32( lib, tableAt + id * 4 );
		int end = BitConverter.ToInt32( lib, tableAt + (id + 1) * 4 );
		var r = new BitReader( lib, start, end - start );

		uint dims = r.Read( 4 ), entries = r.Read( 14 );
		w.Write( 0x564342, 24 ); w.Write( dims, 16 ); w.Write( entries, 24 );
		uint ordered = Copy( r, w, 1 );
		if ( ordered != 0 )
		{
			Copy( r, w, 5 );
			uint current = 0;
			while ( current < entries ) current += Copy( r, w, ILog( entries - current ) );
		}
		else
		{
			int lenLen = (int)r.Read( 3 );
			uint sparse = r.Read( 1 );
			w.Write( sparse, 1 );
			for ( uint i = 0; i < entries; i++ )
			{
				bool present = true;
				if ( sparse != 0 ) present = Copy( r, w, 1 ) != 0;
				if ( present ) w.Write( r.Read( lenLen ), 5 );
			}
		}
		uint lookup = r.Read( 1 );
		w.Write( lookup, 4 );
		if ( lookup == 1 )
		{
			Copy( r, w, 32 ); Copy( r, w, 32 );
			int valueLen = (int)Copy( r, w, 4 ) + 1;
			Copy( r, w, 1 );
			uint quantvals = QuantVals( entries, dims );
			for ( uint i = 0; i < quantvals; i++ ) Copy( r, w, valueLen );
		}
	}

	static uint QuantVals( uint entries, uint dims )
	{
		int bits = ILog( entries );
		long vals = entries >> (int)((bits - 1) * (dims - 1) / dims);
		while ( true )
		{
			long acc = 1, acc1 = 1;
			for ( int i = 0; i < dims; i++ ) { acc *= vals; acc1 *= vals + 1; }
			if ( acc <= entries && acc1 > entries ) return (uint)vals;
			if ( acc > entries ) vals--; else vals++;
		}
	}

	sealed class BitReader( byte[] d, int start, int length )
	{
		long bit;
		public uint Read( int n )
		{
			uint v = 0;
			for ( int i = 0; i < n; i++ )
			{
				long byteAt = bit >> 3;
				uint b = byteAt < length ? (uint)(d[start + byteAt] >> (int)(bit & 7)) & 1 : 0;
				v |= b << i;
				bit++;
			}
			return v;
		}
	}

	sealed class BitWriter
	{
		readonly List<byte> bytes = new();
		int used = 8;
		public void Write( uint v, int n )
		{
			for ( int i = 0; i < n; i++ )
			{
				if ( used == 8 ) { bytes.Add( 0 ); used = 0; }
				if ( ((v >> i) & 1) != 0 ) bytes[^1] |= (byte)(1 << used);
				used++;
			}
		}
		public byte[] ToArray() => bytes.ToArray();
	}

	/// <summary>Minimal Ogg page writer: one packet per page (split across pages when large).</summary>
	sealed class OggWriter
	{
		readonly MemoryStream ms = new();
		uint sequence;
		bool ended;
		const uint Serial = 0x4D415254;

		public void WritePacket( byte[] packet, ulong granule, bool first = false, bool last = false )
		{
			int pos = 0;
			bool continued = false;
			do
			{
				int chunk = Math.Min( packet.Length - pos, 255 * 255 );
				bool finishes = pos + chunk == packet.Length;
				var lacing = new List<byte>();
				int left = chunk;
				while ( left >= 255 ) { lacing.Add( 255 ); left -= 255; }
				if ( finishes ) lacing.Add( (byte)left );
				else if ( left > 0 ) { lacing.Add( (byte)left ); }

				byte flags = 0;
				if ( continued ) flags |= 1;
				if ( first && pos == 0 ) flags |= 2;
				if ( last && finishes ) { flags |= 4; ended = true; }
				var page = new List<byte>();
				page.AddRange( Encoding.ASCII.GetBytes( "OggS" ) );
				page.Add( 0 );
				page.Add( flags );
				page.AddRange( BitConverter.GetBytes( finishes ? granule : ulong.MaxValue ) );
				page.AddRange( BitConverter.GetBytes( Serial ) );
				page.AddRange( BitConverter.GetBytes( sequence++ ) );
				page.AddRange( new byte[4] );
				page.Add( (byte)lacing.Count );
				page.AddRange( lacing );
				for ( int i = 0; i < chunk; i++ ) page.Add( packet[pos + i] );
				var arr = page.ToArray();
				uint crc = Crc( arr );
				BitConverter.GetBytes( crc ).CopyTo( arr, 22 );
				ms.Write( arr );
				pos += chunk;
				continued = true;
			} while ( pos < packet.Length );
		}

		public void FinishIfOpen( ulong granule )
		{
			if ( ended ) return;
			// Close the stream with an empty end-of-stream page.
			var page = new List<byte>();
			page.AddRange( Encoding.ASCII.GetBytes( "OggS" ) );
			page.Add( 0 ); page.Add( 4 );
			page.AddRange( BitConverter.GetBytes( granule ) );
			page.AddRange( BitConverter.GetBytes( Serial ) );
			page.AddRange( BitConverter.GetBytes( sequence++ ) );
			page.AddRange( new byte[4] );
			page.Add( 0 );
			var arr = page.ToArray();
			BitConverter.GetBytes( Crc( arr ) ).CopyTo( arr, 22 );
			ms.Write( arr );
			ended = true;
		}

		public byte[] ToArray() => ms.ToArray();

		static readonly uint[] Table = BuildTable();
		static uint[] BuildTable()
		{
			var t = new uint[256];
			for ( uint i = 0; i < 256; i++ )
			{
				uint r = i << 24;
				for ( int j = 0; j < 8; j++ ) r = (r & 0x80000000) != 0 ? (r << 1) ^ 0x04C11DB7 : r << 1;
				t[i] = r;
			}
			return t;
		}
		static uint Crc( byte[] d )
		{
			uint crc = 0;
			foreach ( var b in d ) crc = (crc << 8) ^ Table[((crc >> 24) & 0xFF) ^ b];
			return crc;
		}
	}
}
