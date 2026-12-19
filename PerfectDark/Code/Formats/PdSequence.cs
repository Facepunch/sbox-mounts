using System;
using System.Collections.Generic;
using System.IO;

namespace PerfectDark.Formats;

public enum PdSongEventKind { Note, Program, Control, Bend, Tempo }

/// <summary>
/// One thing that happens in a song. For a note A is the key and B how hard it is struck; for a
/// program change A is the instrument; for a control A is which and B its value; for a bend A is
/// the 14-bit amount (8192 is none); for a tempo A is microseconds a beat.
/// </summary>
public struct PdSongEvent
{
	public int Tick, Channel, A, B, Duration;
	public PdSongEventKind Kind;
}

public sealed class PdSong
{
	/// <summary>Ticks in a beat.</summary>
	public int Division = 48;

	/// <summary>In the order they happen.</summary>
	public List<PdSongEvent> Events = new();

	/// <summary>Where the song ends, or where it comes back round if it loops.</summary>
	public int LengthTicks;

	public bool Loops;
}

/// <summary>
/// Reads a song in the console's compact sequence format: sixteen track offsets, the ticks per
/// beat, then the tracks. A track is a run of events each led by a wait (in a variable number of
/// bytes), much as in a MIDI file, with three differences: a note carries its length and has no
/// "off" event; a 0xFE byte means "read some earlier bytes again here"; and loops are marked with
/// their own events, counted or endless.
///
/// Most of the game's songs loop for ever. Such a song's length is taken as its longest track's
/// loop, and shorter loops are followed round until then.
///
/// This is the standard format of the console's audio library, described in its SDK documentation.
/// </summary>
public static class PdSequenceReader
{
	const int Tracks = 16, MostEvents = 400000;

	public static PdSong Read( byte[] file )
	{
		if ( file is null || file.Length < 68 ) throw new InvalidDataException( "sequence file is too small" );

		var song = new PdSong { Division = Math.Max( Be.S32( file, 64 ), 1 ) };

		// First find how long the song is, stopping each track at its first endless loop.
		int length = 0, noteEnd = 0;
		bool endless = false;
		for ( int t = 0; t < Tracks; t++ )
		{
			var scratch = new List<PdSongEvent>();
			var (end, looped) = ReadTrack( file, t, scratch, -1 );
			length = Math.Max( length, end );
			endless |= looped;
			foreach ( var e in scratch ) if ( e.Kind == PdSongEventKind.Note ) noteEnd = Math.Max( noteEnd, e.Tick + e.Duration );
		}

		song.Loops = endless;
		song.LengthTicks = endless ? length : Math.Max( length, noteEnd );

		for ( int t = 0; t < Tracks; t++ ) ReadTrack( file, t, song.Events, endless ? song.LengthTicks : -1 );

		// A stable sort: events at the same moment stay in track order, controls before the notes they set up.
		var order = new int[song.Events.Count];
		for ( int i = 0; i < order.Length; i++ ) order[i] = i;
		var events = song.Events;
		Array.Sort( order, ( a, b ) => events[a].Tick != events[b].Tick ? events[a].Tick.CompareTo( events[b].Tick ) : a.CompareTo( b ) );
		var sorted = new List<PdSongEvent>( order.Length );
		foreach ( int i in order ) sorted.Add( events[i] );
		song.Events = sorted;
		return song;
	}

	sealed class Cursor
	{
		public byte[] D;
		public int At;
		int _resume = -1, _left;

		/// <summary>The next byte of the track, following "read earlier bytes again" markers.</summary>
		public int Next()
		{
			if ( _left > 0 )
			{
				int value = Raw();
				if ( --_left == 0 ) At = _resume;
				return value;
			}

			int b = Raw();
			if ( b != 0xFE ) return b;

			int high = Raw();
			if ( high == 0xFE ) return 0xFE;

			int low = Raw(), count = Raw();
			_resume = At;
			_left = count;
			At -= (high << 8 | low) + 4;
			if ( count == 0 ) { At = _resume; return Next(); }
			return Next();
		}

		public int Raw()
		{
			if ( At < 0 || At >= D.Length ) throw new EndOfStreamException();
			return D[At++];
		}

		public int Length()
		{
			int value = 0;
			for ( int i = 0; i < 4; i++ )
			{
				int b = Next();
				value = value << 7 | b & 0x7F;
				if ( (b & 0x80) == 0 ) break;
			}
			return value;
		}
	}

	/// <summary>
	/// Adds one track's events. With no limit, stops at the first endless loop and says so. With a
	/// limit, follows endless loops round until that tick. Returns the tick the track ended at.
	/// </summary>
	static (int End, bool Endless) ReadTrack( byte[] file, int track, List<PdSongEvent> events, int limit )
	{
		int start = Be.S32( file, track * 4 );
		if ( start <= 0 || start >= file.Length ) return (0, false);

		var c = new Cursor { D = file, At = start };
		var counters = new Dictionary<int, int>();
		int tick = 0, status = 0, made = 0;

		try
		{
			while ( made++ < MostEvents )
			{
				tick += c.Length();
				if ( limit >= 0 && tick >= limit ) return (limit, true);

				int first = c.Next();
				if ( first == 0xFF )
				{
					int type = c.Next();
					if ( type == 0x51 )
					{
						int tempo = c.Next() << 16 | c.Next() << 8 | c.Next();
						events.Add( new PdSongEvent { Tick = tick, Kind = PdSongEventKind.Tempo, A = tempo } );
					}
					else if ( type == 0x2F ) return (tick, false);
					else if ( type == 0x2E )
					{
						c.Next();
						c.Next();
					}
					else if ( type == 0x2D )
					{
						// A loop's end: how many times in all, how many are left, and how far back to go.
						int total = c.Raw();
						int counterAt = c.At;
						int left = counters.TryGetValue( counterAt, out int known ) ? known : c.D[counterAt < c.D.Length ? counterAt : throw new EndOfStreamException()];
						c.Raw();
						int back = c.Raw() << 24 | c.Raw() << 16 | c.Raw() << 8 | c.Raw();

						if ( left == 0 )
						{
							counters[counterAt] = total;
							continue;
						}

						if ( left == 0xFF )
						{
							if ( limit < 0 ) return (tick, true);
						}
						else counters[counterAt] = left - 1;

						c.At -= back;
					}
					continue;
				}

				int data;
				if ( (first & 0x80) != 0 )
				{
					status = first;
					data = c.Next();
				}
				else data = first;   // same kind of event as the last one

				int kind = status & 0xF0, channel = status & 0x0F;
				if ( kind == 0 ) return (tick, false);

				int second = kind is 0xC0 or 0xD0 ? 0 : c.Next();
				switch ( kind )
				{
					case 0x90:
						int duration = c.Length();
						if ( second > 0 ) events.Add( new PdSongEvent { Tick = tick, Channel = channel, Kind = PdSongEventKind.Note, A = data, B = second, Duration = duration } );
						break;
					case 0xB0:
						events.Add( new PdSongEvent { Tick = tick, Channel = channel, Kind = PdSongEventKind.Control, A = data, B = second } );
						break;
					case 0xC0:
						events.Add( new PdSongEvent { Tick = tick, Channel = channel, Kind = PdSongEventKind.Program, A = data } );
						break;
					case 0xE0:
						events.Add( new PdSongEvent { Tick = tick, Channel = channel, Kind = PdSongEventKind.Bend, A = second << 7 | data } );
						break;
				}
			}
		}
		catch ( EndOfStreamException )
		{
			// A track that runs off the end of its file just stops.
		}

		return (tick, false);
	}
}

/// <summary>
/// The cartridge's list of songs: a count, then for each an offset from the start of the list and
/// its unpacked and packed sizes. Each song is packed the same way the game's files are.
/// </summary>
public sealed class PdSequences
{
	readonly byte[] _rom;
	readonly int _offset;

	public int Count { get; }

	public PdSequences( byte[] rom, int offset )
	{
		_rom = rom;
		_offset = offset;
		if ( offset < 0 || offset + 4 > rom.Length ) throw new InvalidDataException( "song list is outside the ROM" );
		Count = Be.U16( rom, offset );
		if ( offset + 4 + (long)Count * 8 > rom.Length ) throw new InvalidDataException( "song list has an impossible count" );
	}

	/// <summary>A song's sequence file, unpacked. Null if the slot is empty.</summary>
	public byte[] Read( int index )
	{
		if ( index < 0 || index >= Count ) throw new InvalidDataException( "no such song" );
		int entry = _offset + 4 + index * 8;
		long at = _offset + (long)Be.U32( _rom, entry );
		int packed = Be.U16( _rom, entry + 6 );
		if ( packed == 0 ) return null;
		if ( at + packed > _rom.Length || !Rzip.Is1173( _rom, (int)at ) ) throw new InvalidDataException( "song is not where the list says" );
		return Rzip.Inflate( _rom, (int)at, out _ );
	}
}
