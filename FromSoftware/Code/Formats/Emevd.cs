using System;

namespace FromSoftware;

/// <summary>EMEVD, the scripts of a map. They are not run: this only finds the doors that they open.</summary>
static class Emevd
{
	const int Magic = 0x00445645, Version = 0xCC;
	const int EventSize = 28, InstructionSize = 24, ParameterSize = 20, MostEvents = 1 << 14, MostInstructions = 1 << 12;

	/// <summary>The groups and numbers of the instructions that matter here.</summary>
	static readonly (int, int) StartEvent = (2000, 0), WaitForButton = (3, 5), PlayAnimation = (2003, 18);

	/// <summary>The text "Open" that is shown at doors. Levers and the like have others.</summary>
	const int OpenText = 10010400;

	/// <summary>
	/// The doors that a script opens, by the number scripts know them by, each with the number of its animation: there the text is
	/// shown at an object, which then plays an animation.
	/// </summary>
	public static Dictionary<int, int> ReadDoors( ArchiveData data )
	{
		if ( data.Int32( 0 ) != Magic || data.Int32( 0x08 ) != Version ) throw new InvalidDataException( "Not a script of this game" );
		int count = data.Int32( 0x10 );
		if ( count is < 0 or > MostEvents ) throw new InvalidDataException( $"Impossible number of events: {count}" );

		var events = new Dictionary<int, long>();
		for ( var i = 0; i < count; i++ )
		{
			var entry = data.UInt32( 0x14 ) + i * (long)EventSize;
			events[data.Int32( entry )] = entry;
		}

		var doors = new Dictionary<int, int>();
		foreach ( var entry in events.Values )
		{
			var instructions = ReadInstructions( data, entry );
			AddDoor( doors, instructions );

			// Others get their numbers from whoever starts them
			foreach ( var (kind, values) in instructions )
				if ( kind == StartEvent && values.Length > 2 && events.TryGetValue( values[1], out var started ) && data.Int32( started + 0x0C ) > 0 )
					AddDoor( doors, ReadInstructions( data, started, values[2..] ) );
		}

		return doors;
	}

	static void AddDoor( Dictionary<int, int> doors, List<((int, int) Kind, int[] Values)> instructions )
	{
		foreach ( var (kind, values) in instructions )
		{
			if ( kind != WaitForButton || values.Length < 7 || values[6] != OpenText || values[2] <= 0 ) continue;
			var played = instructions.FirstOrDefault( x => x.Kind == PlayAnimation && x.Values.Length > 1 && x.Values[0] == values[2] ).Values;
			if ( played is not null && played[1] >= 0 ) doors[values[2]] = played[1];
		}
	}

	/// <summary>The instructions of an event with their values, some of which <paramref name="given"/> ones replace.</summary>
	static List<((int, int) Kind, int[] Values)> ReadInstructions( ArchiveData data, long entry, int[] given = null )
	{
		int count = data.Int32( entry + 0x04 ), replaced = data.Int32( entry + 0x0C );
		if ( count is < 0 or > MostInstructions || replaced is < 0 or > MostInstructions ) throw new InvalidDataException( $"Impossible event {data.Int32( entry )}" );

		var instructions = new List<((int, int), int[] Values)>();
		for ( var i = 0; i < count; i++ )
		{
			var place = data.UInt32( 0x1C ) + data.UInt32( entry + 0x08 ) + i * (long)InstructionSize;
			var values = new int[Math.Clamp( data.Int32( place + 0x08 ), 0, 1 << 10 ) / sizeof( int )];
			for ( var j = 0; j < values.Length; j++ ) values[j] = data.Int32( data.UInt32( 0x44 ) + data.UInt32( place + 0x0C ) + j * (long)sizeof( int ) );
			instructions.Add( ((data.Int32( place ), data.Int32( place + 0x04 )), values) );
		}

		for ( var i = 0; i < replaced && given is not null; i++ )
		{
			// Smaller values than whole numbers are for nothing that matters here
			var place = data.UInt32( 0x34 ) + data.UInt32( entry + 0x10 ) + i * (long)ParameterSize;
			int line = data.Int32( place ), to = data.Int32( place + 0x04 ) / sizeof( int ), from = data.Int32( place + 0x08 ) / sizeof( int );
			if ( data.Int32( place + 0x0C ) != sizeof( int ) || (uint)line >= (uint)count || (uint)from >= (uint)given.Length ) continue;
			var values = instructions[line].Values;
			if ( (uint)to < (uint)values.Length ) values[to] = given[from];
		}

		return instructions;
	}
}
