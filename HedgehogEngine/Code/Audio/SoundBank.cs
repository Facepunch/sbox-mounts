using System;
using System.Buffers.Binary;

namespace HedgehogEngine;

/// <summary>
/// CRI ADX: a big-endian header ({ u16 0x8000, u16 data offset - 4, u8 encoding, u8 frame size, u8 bits, u8 channels,
/// u32 rate, u32 samples, u16 high-pass cutoff, u8 version, u8 flags }), then frames per channel of a u16 scale and
/// 4-bit deltas, predicted from the last two samples with coefficients derived from the cutoff.
/// </summary>
static class Adx
{
	public static (short[] Samples, int Channels, int Rate) Decode( byte[] data )
	{
		if ( data.Length < 0x14 || data[0] != 0x80 || data[1] != 0 )
			throw new InvalidDataException( "Not an ADX stream." );
		int start = BinaryPrimitives.ReadUInt16BigEndian( data.AsSpan( 2 ) ) + 4;
		int frameSize = data[5], channels = data[7];
		int rate = (int)BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( 8 ) );
		int total = (int)BinaryPrimitives.ReadUInt32BigEndian( data.AsSpan( 12 ) );
		int cutoff = BinaryPrimitives.ReadUInt16BigEndian( data.AsSpan( 16 ) );
		if ( data[4] != 3 || data[6] != 4 ) throw new NotSupportedException( $"ADX encoding {data[4]}/{data[6]} bits isn't supported." );
		if ( data[0x13] is 8 or 9 ) throw new NotSupportedException( "Encrypted ADX isn't supported." );

		double a = Math.Sqrt( 2 ) - Math.Cos( 2 * Math.PI * cutoff / rate ), b = Math.Sqrt( 2 ) - 1;
		double c = (a - Math.Sqrt( (a + b) * (a - b) )) / b;
		int coef1 = (int)Math.Floor( c * 8192 ), coef2 = (int)Math.Floor( c * c * -4096 );

		int perFrame = (frameSize - 2) * 2;
		var samples = new short[total * channels];
		var history = new int[channels * 2];
		for ( int frame = 0, offset = start; frame * perFrame < total; frame++ )
		{
			for ( int ch = 0; ch < channels; ch++, offset += frameSize )
			{
				if ( offset + frameSize > data.Length ) return (samples, channels, rate);
				int scale = BinaryPrimitives.ReadUInt16BigEndian( data.AsSpan( offset ) ) + 1;
				ref int h1 = ref history[ch * 2];
				ref int h2 = ref history[ch * 2 + 1];
				for ( int i = 0; i < perFrame; i++ )
				{
					int index = frame * perFrame + i;
					if ( index >= total ) break;
					int nibble = data[offset + 2 + i / 2];
					nibble = (i & 1) == 0 ? nibble >> 4 : nibble & 15;
					if ( nibble >= 8 ) nibble -= 16;
					int sample = Math.Clamp( nibble * scale + ((coef1 * h1 + coef2 * h2) >> 12), short.MinValue, short.MaxValue );
					h2 = h1;
					h1 = sample;
					samples[index * channels + ch] = (short)sample;
				}
			}
		}
		return (samples, channels, rate);
	}
}

/// <summary>
/// A .csb sound bank: @UTF tables CUE (name -> synth), SYNTH (tracks linking down to waveforms, with volume) and
/// SOUND_ELEMENT (ADX data, split into an intro and a loop part). Cues become SoundFiles on first use.
/// <para>
/// The remaster has each bank as an .acb instead: one @UTF row of nested tables, CueNameTable (name -> cue), CueTable
/// (-> sequence), SequenceTable (-> tracks), TrackTable (-> a note-on event and a volume), SynthTable (-> waveform)
/// and WaveformTable (-> an HCA stream in the embedded AwbFile archive).
/// </para>
/// </summary>
sealed class SoundBank
{
	readonly UtfTable cues, synths, elements;
	readonly UtfTable acb;
	readonly Dictionary<string, UtfTable> tables = new();
	readonly string name;
	byte[] waves;

	SoundBank( string name, byte[] file )
	{
		this.name = name;
		var root = new UtfTable( file );
		if ( root.Rows > 0 && root.Blob( 0, "CueNameTable" ) is not null )
		{
			acb = root;
			return;
		}
		UtfTable Table( string table ) => root.Find( "name", table ) is >= 0 and var r && root.Blob( r, "utf" ) is { } b ? new UtfTable( b ) : null;
		cues = Table( "CUE" );
		synths = Table( "SYNTH" );
		elements = Table( "SOUND_ELEMENT" );
	}

	static readonly Dictionary<string, SoundBank> banks = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The bank <paramref name="file"/> (e.g. 52ENM_MTR.csb) out of archive <paramref name="archive"/>, cached.</summary>
	public static SoundBank Get( GenerationsMount host, string archive, string file )
	{
		var key = $"{archive}/{file}";
		lock ( banks )
		{
			if ( banks.TryGetValue( key, out var bank ) ) return bank;
			var source = host?.FindArchive( archive );
			var remastered = System.IO.Path.ChangeExtension( file, ".acb" );
			if ( source?.TryRead( file ) is { } data ) return banks[key] = new SoundBank( key, data );
			return banks[key] = source?.TryRead( remastered ) is { } acb ? new SoundBank( $"{archive}/{remastered}", acb ) : null;
		}
	}

	public static void Clear()
	{
		lock ( banks ) banks.Clear();
	}

	/// <summary>
	/// A cue's synth tree: a waveform, or a track whose children all play together (layers, cmplxtype 0), take turns
	/// one per play (sequential, 2 and 6: Shadow's jet shoes push left, then right) or one picked at random (1 and 3).
	/// Volumes are thousandths and multiply down the tree.
	/// </summary>
	public sealed record Node( SoundFile Sound, SoundFile Loop, float Volume, Node[] Children, int Mode )
	{
		int turn;

		/// <summary>
		/// The sounds one play of this node makes, with their volumes. <paramref name="looping"/> takes waveforms'
		/// looping versions (their loop part repeating after the intro) where they have one.
		/// </summary>
		public IEnumerable<(SoundFile Sound, float Volume)> Pick( float volume = 1, bool looping = false )
		{
			volume *= Volume;
			if ( Sound is not null ) return [(looping ? Loop ?? Sound : Sound, volume)];
			if ( Children.Length == 0 ) return [];
			return Mode switch
			{
				2 or 6 => Children[turn++ % Children.Length].Pick( volume, looping ),
				1 or 3 => Game.Random.FromArray( Children ).Pick( volume, looping ),
				_ => Children.SelectMany( c => c.Pick( volume, looping ) ),
			};
		}
	}

	readonly Dictionary<string, Node> built = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>The cue's synth tree, or null when the bank has no such cue.</summary>
	public Node Cue( string cue )
	{
		lock ( built )
		{
			if ( built.TryGetValue( cue, out var existing ) ) return existing;
			if ( acb is not null )
			{
				UtfTable names = Table( "CueNameTable" ), table = Table( "CueTable" );
				int named = names.Find( "CueName", cue ), index = named < 0 ? -1 : (int)names.Long( named, "CueIndex", -1 );
				return built[cue] = table is null || index < 0 || index >= table.Rows ? null : Sequence( (int)table.Long( index, "ReferenceIndex", -1 ), 0 );
			}
			int row = cues?.Find( "name", cue ) ?? -1;
			return built[cue] = row < 0 ? null : Synth( cues.String( row, "synth" ), 0 );
		}
	}

	Node Synth( string synth, int depth )
	{
		int row = synths?.Find( "synname", synth ) ?? -1;
		if ( row < 0 || depth > 8 ) return null;
		// Underwater-only branches (the uw_switch AISAC's "on" side) are left out: nothing here is underwater.
		if ( synths.String( row, "issetname" )?.Contains( "uw_switch2" ) == true ) return null;
		float volume = synths.Long( row, "volume", 1000 ) / 1000f;
		var links = (synths.String( row, "lnkname" ) ?? "").Split( (char)10, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries );
		if ( synths.Long( row, "syntype" ) == 0 )
			return Element( links.FirstOrDefault() ) is ({ } sound, var loop) ? new Node( sound, loop, volume, [], 0 ) : null;
		var children = links.Select( l => Synth( l, depth + 1 ) ).Where( c => c is not null ).ToArray();
		return new Node( null, null, volume, children, (int)synths.Long( row, "cmplxtype" ) );
	}

	// The element once through, and (when it has a loop part) a version that repeats from the loop part on.
	(SoundFile Once, SoundFile Loop) Element( string element )
	{
		int row = element is null ? -1 : elements?.Find( "name", element ) ?? -1;
		if ( row < 0 || elements.Blob( row, "data" ) is not { } parts ) return default;
		var table = new UtfTable( parts );
		var pcm = new List<short>();
		int channels = 1, rate = 32000, loopStart = -1;
		for ( int part = 0; part < table.Rows; part++ )
		{
			if ( table.Blob( part, "data" ) is not { } adx ) continue;
			try
			{
				var decoded = Adx.Decode( adx );
				if ( table.Long( part, "lpflg" ) != 0 && loopStart < 0 ) loopStart = pcm.Count / decoded.Channels;
				(channels, rate) = (decoded.Channels, decoded.Rate);
				pcm.AddRange( decoded.Samples );
			}
			catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException )
			{
				Log.Warning( $"{name}: {element}: {e.Message}" );
			}
		}
		return Sounds( element, pcm.ToArray(), channels, rate, loopStart, pcm.Count / channels );
	}

	// The samples once through, and (when they loop) a version that repeats from loopStart on at loopEnd.
	(SoundFile Once, SoundFile Loop) Sounds( string element, short[] pcm, int channels, int rate, int loopStart, int loopEnd )
	{
		if ( pcm.Length == 0 ) return default;
		var bytes = new byte[pcm.Length * 2];
		Buffer.BlockCopy( pcm, 0, bytes, 0, bytes.Length );
		SoundFile Make( string suffix, int loop, int end )
		{
			var sound = SoundFile.FromPcm( $"hedgehog/{name}/{element}{suffix}.vsnd", bytes.AsSpan( 0, end * channels * 2 ), new SoundFile.PcmOptions { Channels = channels, Rate = (uint)rate, LoopStart = loop } );
			_ = sound.LoadAsync(); // native sounds load in the background; start now so the first play isn't skipped
			return sound;
		}
		return (Make( "", -1, pcm.Length / channels ), loopStart >= 0 && loopStart < loopEnd ? Make( "_loop", loopStart, loopEnd ) : null);
	}

	UtfTable Table( string column )
	{
		if ( !tables.TryGetValue( column, out var table ) )
			tables[column] = table = acb.Blob( 0, column ) is { } blob ? new UtfTable( blob ) : null;
		return table;
	}

	static int U16( byte[] data, int at ) => BinaryPrimitives.ReadUInt16BigEndian( data.AsSpan( at ) );

	// A row's command list out of one of the command tables: { u16 code, u8 size, data } entries.
	IEnumerable<(int Code, byte[] List, int At)> Commands( string table, long row )
	{
		if ( Table( table ) is not { } commands || row < 0 || row >= commands.Rows || commands.Blob( (int)row, "Command" ) is not { } list ) yield break;
		for ( int at = 0; at + 3 <= list.Length && at + 3 + list[at + 2] <= list.Length; at += 3 + list[at + 2] )
			yield return (U16( list, at ), list, at + 3);
	}

	// Command 87 is a volume in hundredths.
	float Volume( string table, long row ) =>
		Commands( table, row ).Where( c => c.Code == 87 && c.List[c.At - 1] >= 2 ).Select( c => U16( c.List, c.At ) / 100f ).FirstOrDefault( 1 );

	// A sequence's tracks play together (type 0), in turn (1 and 6) or one at random (3 and 4). Each track's note-on
	// event (command 2000: { u16 kind, u16 index }) starts a synth holding one waveform (kind 2) or another sequence (3).
	Node Sequence( int row, int depth )
	{
		UtfTable sequences = Table( "SequenceTable" ), tracks = Table( "TrackTable" ), controls = Table( "GlobalAisacReferenceTable" );
		if ( sequences is null || tracks is null || row < 0 || row >= sequences.Rows || depth > 8 ) return null;
		// Underwater-only variants hang off the uw_switch2 control, as in the original's banks, and are left out.
		long control = sequences.Long( row, "GlobalAisacStartIndex" ), last = control + sequences.Long( row, "GlobalAisacNumRefs" );
		for ( ; controls is not null && control < Math.Min( last, controls.Rows ); control++ )
			if ( controls.String( (int)control, "Name" )?.Contains( "uw_switch2" ) == true ) return null;

		var children = new List<Node>();
		var indices = sequences.Blob( row, "TrackIndex" ) ?? [];
		for ( int i = 0; i + 2 <= indices.Length; i += 2 )
		{
			int track = U16( indices, i );
			if ( track >= tracks.Rows ) continue;
			float volume = Volume( "TrackCommandTable", tracks.Long( track, "CommandIndex", -1 ) );
			foreach ( var (code, list, at) in Commands( "TrackEventTable", tracks.Long( track, "EventIndex", -1 ) ) )
			{
				if ( code != 2000 || list[at - 1] < 4 ) continue;
				var node = U16( list, at ) == 3 ? Sequence( U16( list, at + 2 ), depth + 1 ) : Waveform( U16( list, at + 2 ) );
				if ( node is not null ) children.Add( node with { Volume = node.Volume * volume } );
			}
		}
		int mode = sequences.Long( row, "Type" ) switch { 1 => 2, 3 => 1, 4 => 3, var type => (int)type }; // as cmplxtype
		return new Node( null, null, Volume( "SeqCommandTable", sequences.Long( row, "CommandIndex", -1 ) ), [.. children], mode );
	}

	Node Waveform( int synth )
	{
		UtfTable synths = Table( "SynthTable" ), waveforms = Table( "WaveformTable" );
		// ReferenceItems: { u16 kind (1: waveform), u16 index }.
		if ( synths is null || waveforms is null || synth >= synths.Rows || synths.Blob( synth, "ReferenceItems" ) is not { Length: >= 4 } items ) return null;
		int row = U16( items, 2 );
		if ( U16( items, 0 ) != 1 || row >= waveforms.Rows || Stream( (int)waveforms.Long( row, "MemoryAwbId", -1 ) ) is not { } stream ) return null;
		try
		{
			var hca = Hca.Decode( stream );
			return Sounds( row.ToString(), hca.Samples, hca.Channels, hca.Rate, hca.LoopStart, hca.LoopEnd ) is ({ } sound, var loop) ? new Node( sound, loop, 1, [], 0 ) : null;
		}
		catch ( Exception e ) when ( e is InvalidDataException or NotSupportedException )
		{
			Log.Warning( $"{name}: waveform {row}: {e.Message}" );
			return null;
		}
	}

	// The bank's streams are an AFS2 archive: { "AFS2", u8 version, u8 offset size (4), u16 id size (2), u32 count,
	// u16 alignment, u16 key }, the ids, then count + 1 offsets, all little-endian. A file starts at its offset
	// rounded up to the alignment and ends at the next offset.
	byte[] Stream( int id )
	{
		waves ??= acb.Blob( 0, "AwbFile" ) ?? [];
		if ( waves.Length < 16 || BitConverter.ToUInt32( waves, 0 ) != 0x32534641 || waves[5] != 4 || BitConverter.ToUInt16( waves, 6 ) != 2 ) return null;
		int count = BitConverter.ToInt32( waves, 8 ), alignment = Math.Max( (int)BitConverter.ToUInt16( waves, 12 ), 1 ), offsets = 16 + count * 2;
		if ( count < 0 || offsets + (count + 1) * 4L > waves.Length ) return null;
		for ( int i = 0; i < count; i++ )
		{
			if ( BitConverter.ToUInt16( waves, 16 + i * 2 ) != id ) continue;
			long start = BitConverter.ToUInt32( waves, offsets + i * 4 ), end = BitConverter.ToUInt32( waves, offsets + i * 4 + 4 );
			start = (start + alignment - 1) / alignment * alignment;
			return start < end && end <= waves.Length ? waves[(int)start..(int)end] : null;
		}
		return null;
	}
}
