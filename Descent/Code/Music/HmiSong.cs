using System;
using System.IO;
using System.Text;

namespace Descent;

// SONGS.C, DIGI.C and d1x-rebirth misc/hmp.c. FM uses HMQ when present.
// The HMI time division is ticks per second. Equal times retain track order.
internal sealed class HmiSong
{
	internal const int Rate = 49716;
	internal readonly record struct Event( int Tick, int Sequence, byte Status, byte A, byte B );
	internal readonly List<Event> Events = [];
	internal readonly int TicksPerSecond, End;
	internal readonly string FileName;
	readonly HmiFm fm;
	readonly Opl chip = new( false );
	int cursor, loopCursor, loopStart, loopEnd;
	readonly long loopSample;
	long sample;

	internal HmiSong( HogFile hog, Stream archive, byte[] driver, int index )
	{
		byte[] Entry( string name ) => hog.ReadBytes( archive, name ) ?? throw new InvalidDataException( name );
		var lines = Encoding.ASCII.GetString( Entry( "descent.sng" ) ).Split( '\n' );
		if ( (uint)index >= 27 || index >= lines.Length ) throw new InvalidDataException( "Song index" );
		var names = lines[index].Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
		if ( names.Length != 3 ) throw new InvalidDataException( "Song banks" );
		string fmName = names[0][..^1] + "q";
		FileName = hog.Entries.ContainsKey( fmName ) ? fmName : names[0];
		var data = Entry( FileName );
		if ( data.Length < 0x308 || !data.AsSpan( 0, 8 ).SequenceEqual( "HMIMIDIP"u8 ) ) throw new InvalidDataException( FileName );
		int tracks = BitConverter.ToInt32( data, 0x30 );
		TicksPerSecond = BitConverter.ToInt32( data, 0x38 );
		if ( tracks is < 1 or > 32 || TicksPerSecond <= 0 ) throw new InvalidDataException( FileName );
		int pos = 0x308;
		for ( int track = 0; track < tracks; track++ )
		{
			int length = BitConverter.ToInt32( data, pos + 4 );
			if ( length < 12 || length > data.Length - pos ) throw new InvalidDataException( FileName );
			int end = pos + length, tick = 0;
			pos += 12;
			byte Take() => pos < end ? data[pos++] : throw new InvalidDataException( FileName );
			while ( pos < end )
			{
				for ( int shift = 0; ; shift += 7 )
				{
					if ( shift > 21 ) throw new InvalidDataException( FileName );
					int v = Take();
					int part = (v & 127) << shift;
					if ( part > int.MaxValue - tick ) throw new InvalidDataException( FileName );
					tick += part;
					if ( v >= 128 ) break;
				}
				byte status = Take();
				if ( status == 255 )
				{
					byte meta = Take();
					int size = 0, b;
					do
					{
						b = Take();
						if ( size > int.MaxValue / 128 ) throw new InvalidDataException( FileName );
						size = size * 128 + (b & 127);
					} while ( b >= 128 );
					if ( size > end - pos ) throw new InvalidDataException( FileName );
					pos += size;
					if ( meta == 47 ) break;
					continue;
				}
				if ( status is < 128 or >= 240 ) throw new InvalidDataException( FileName );
				byte one = Take(), two = status is >= 192 and < 224 ? (byte)0 : Take();
				if ( status >> 4 == 11 && one is 109 or 110 or 111 )
				{
					if ( one == 110 && loopStart == 0 ) loopStart = tick;
					if ( one == 111 && loopEnd == 0 ) loopEnd = tick;
					continue;
				}
				if ( one >= 128 || two >= 128 ) throw new InvalidDataException( FileName );
				Events.Add( new( tick, Events.Count, status, one, two ) );
			}
			End = Math.Max( End, tick );
			pos = end;
		}
		if ( End == 0 || Events.Count == 0 ) throw new InvalidDataException( FileName );
		Events.Sort( ( a, b ) => a.Tick != b.Tick ? a.Tick.CompareTo( b.Tick ) : a.Sequence.CompareTo( b.Sequence ) );
		if ( loopEnd > 0 ) End = loopEnd;
		// A positive interval in ticks can still contain no PCM samples.
		// Reject it before Fill can retry the same output sample forever.
		loopSample = ((long)loopStart * Rate + TicksPerSecond - 1) / TicksPerSecond;
		if ( loopSample * TicksPerSecond >= (long)End * Rate ) throw new InvalidDataException( FileName );
		while ( loopCursor < Events.Count && Events[loopCursor].Tick < loopStart ) loopCursor++;
		fm = new HmiFm( driver, Entry( names[1] ), Entry( names[2] ), chip.Write );
	}

	internal void Dispatch( Event e ) => fm.Send( e.Status, e.A, e.B );

	internal int Fill( Span<short> pcm, bool repeat = false )
	{
		for ( int i = 0; i < pcm.Length; i++ )
		{
			long time = sample * TicksPerSecond;
			while ( cursor < Events.Count && (long)Events[cursor].Tick * Rate <= time ) Dispatch( Events[cursor++] );
			if ( time >= (long)End * Rate )
			{
				if ( !repeat ) return i;
				cursor = loopCursor;
				sample = loopSample;
				i--;
				continue;
			}
			pcm[i] = (short)chip.Sample();
			sample++;
		}
		return pcm.Length;
	}
}
