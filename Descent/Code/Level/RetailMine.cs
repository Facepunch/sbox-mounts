using System;
using System.Text;

namespace Descent;

// GAMEMINE.C load_mine_data_compiled_new, GAMESAVE.C load_game_data.
// One immutable definition per load. No references to the archive, scene or current mount.
internal sealed partial class RetailMine
{
	internal readonly record struct Uvl( float U, float V, float Light );
	internal readonly record struct Side( int Child, int Wall, int Texture, int Overlay, ReadOnlyMemory<Uvl> Corners, PlanePair Planes );
	internal sealed record Segment( ReadOnlyMemory<short> Vertices, ReadOnlyMemory<Side> Sides,
		int Special, int Generator, int Value, float Light );
	internal readonly record struct Wall( int Segment, int Side, int Health, int Linked, byte Type, byte Flags,
		byte State, int Trigger, int Clip, byte Keys );
	internal readonly record struct Link( int Segment, int Side );
	internal sealed record Trigger( byte Type, short Flags, int Value, int Time, int LinkNumber, ReadOnlyMemory<Link> Targets );
	internal readonly record struct Generator( uint Robots, int Health, int Interval, short Segment, short Station );
	internal sealed record Placement( int Index, byte Type, byte Id, byte Control, byte Movement, byte Render,
		byte Flags, short Segment, Point Position, Point Right, Point Up, Point Forward, int Size, int Shields,
		Point LastPosition, int ContainsType, int ContainsId, int ContainsCount, ReadOnlyMemory<byte> Motion,
		ReadOnlyMemory<byte> Controller, ReadOnlyMemory<byte> Appearance )
	{
		internal int Behavior => Control == 1 ? Controller.Span[0] : -1;
		internal ReadOnlyMemory<byte> AiFlags => Control == 1 ? Controller.Slice( 1, 11 ) : default;
		internal int HideSegment => Control == 1 ? BitConverter.ToInt16( Controller.Span[12..] ) : -1;
		internal int Quantity => Control != 13 ? 0 : Id == 13 ? 196 : BitConverter.ToInt32( Controller.Span );
	}

	internal string Name { get; }
	internal ReadOnlyMemory<Point> Points { get; }
	internal ReadOnlyMemory<Segment> Segments { get; }
	internal ReadOnlyMemory<Placement> Objects { get; }
	internal ReadOnlyMemory<Wall> Walls { get; }
	internal ReadOnlyMemory<Trigger> Triggers { get; }
	internal ReadOnlyMemory<Link> Reactor { get; }
	internal ReadOnlyMemory<Generator> Generators { get; }
	internal Side GetSide( int segment, int side ) => Segments.Span[segment].Sides.Span[side];

	internal int ConnectedSide( int segment, int side )
	{
		int child = GetSide( segment, side ).Child;
		if ( child >= 0 )
			for ( int i = 0; i < 6; i++ )
				if ( GetSide( child, i ).Child == segment ) return i;
		return -1;
	}

	internal RetailMine( byte[] data )
	{
		using var stream = new MemoryStream( data, false );
		using var r = new BinaryReader( stream );
		if ( r.ReadInt32() != 0x504c564c || r.ReadInt32() != 1 ) throw new InvalidDataException( "Expected retail LVLP v1" );
		int mine = r.ReadInt32(), game = r.ReadInt32();
		stream.Position = mine;
		if ( r.ReadByte() != 0 ) throw new InvalidDataException( "Unknown compiled mine" );
		var points = new Point[r.ReadUInt16()];
		var segments = new Segment[r.ReadUInt16()];
		Points = points;
		Segments = segments;
		Point Vector() => new( r.ReadInt32(), r.ReadInt32(), r.ReadInt32() );
		for ( int i = 0; i < points.Length; i++ ) points[i] = Vector();
		for ( int i = 0; i < segments.Length; i++ ) segments[i] = ReadSegment( r );
		if ( stream.Position != game || r.ReadUInt16() != 0x6705 || r.ReadUInt16() != 25 || r.ReadInt32() != 119 )
			throw new InvalidDataException( "Expected retail v25 game data" );
		stream.Position = game + 35;
		(int Offset, int Count, int Size) Table() => (r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
		var objects = Table();
		var walls = Table();
		var doors = Table();
		var triggers = Table();
		Table(); // obsolete links
		var reactor = Table();
		var generators = Table();
		int start = (int)stream.Position;
		while ( r.ReadByte() != 0 ) { }
		Name = Encoding.ASCII.GetString( data, start, (int)stream.Position - start - 1 );
		if ( doors.Count != 0 ) throw new InvalidDataException( "Unexpected saved active doors" );

		ReadOnlyMemory<byte> Payload( int length )
		{
			var bytes = r.ReadBytes( length );
			if ( bytes.Length != length ) throw new EndOfStreamException();
			return bytes;
		}
		stream.Position = objects.Offset;
		var placements = new Placement[objects.Count];
		for ( int i = 0; i < placements.Length; i++ )
		{
			byte type = r.ReadByte(), id = r.ReadByte(), control = r.ReadByte(), movement = r.ReadByte(), render = r.ReadByte();
			placements[i] = new( i, type, id, control, movement, render, r.ReadByte(), r.ReadInt16(),
				Vector(), Vector(), Vector(), Vector(), r.ReadInt32(), r.ReadInt32(), Vector(),
				r.ReadSByte(), r.ReadSByte(), r.ReadSByte(),
				Payload( movement switch { 0 => 0, 1 => 64, 3 => 12, _ => throw new InvalidDataException( "Movement" ) } ),
				Payload( control switch { 1 => 24, 2 => 10, 9 => 8, 13 or 14 => 4, 0 or 4 or 5 or 12 or 16 => 0, _ => throw new InvalidDataException( "Controller" ) } ),
				Payload( render switch { 0 or 3 => 0, 1 or 6 => 72, 2 or 4 or 5 or 7 => 9, _ => throw new InvalidDataException( "Renderer" ) } ) );
		}
		Objects = placements;
		if ( walls.Count > 0 && stream.Position != walls.Offset ) throw new InvalidDataException( "Object extent" );

		T[] Rows<T>( (int Offset, int Count, int Size) table, int size, Func<T> read )
		{
			if ( table.Count == 0 ) return [];
			if ( table.Size != size || table.Offset < 0 || (long)table.Count * size > data.Length - table.Offset )
				throw new InvalidDataException( "Level table extent" );
			stream.Position = table.Offset;
			var rows = new T[table.Count];
			for ( int i = 0; i < rows.Length; i++ ) rows[i] = read();
			return rows;
		}
		Link[] Links()
		{
			int count = r.ReadInt16();
			if ( (uint)count > 10 ) throw new InvalidDataException( "Link count" );
			var links = new Link[count];
			for ( int i = 0; i < 20; i++ )
			{
				int value = r.ReadInt16();
				if ( i < count ) links[i] = new( value, -1 );
				else if ( i >= 10 && i - 10 < count ) links[i - 10] = new( links[i - 10].Segment, value );
			}
			return links;
		}
		Walls = Rows( walls, 24, () =>
		{
			var wall = new Wall( r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadByte(), r.ReadByte(),
				r.ReadByte(), r.ReadSByte(), r.ReadSByte(), r.ReadByte() );
			r.ReadInt16();
			return wall;
		} );
		Triggers = Rows( triggers, 54, () => new Trigger( r.ReadByte(), r.ReadInt16(), r.ReadInt32(), r.ReadInt32(), r.ReadSByte(), Links() ) );
		Reactor = Rows( reactor, 42, Links ).LastOrDefault() ?? [];
		var makers = Rows( generators, 16, () => new Generator( r.ReadUInt32(), r.ReadInt32(), r.ReadInt32(), r.ReadInt16(), r.ReadInt16() ) );
		if ( makers.Length > 20 ) throw new InvalidDataException( "Exceeded MAX_ROBOT_CENTERS" );
		// GAMEMINE.C fuelcen_activate numbers stations and makers independently
		// in segment order. GAMESAVE.C relinks masks to those runtime stations.
		// Level 19 has a stale saved segnum and level 24 a missing matcen_num.
		int station = 0, maker = 0;
		for ( int s = 0; s < segments.Length; s++ )
		{
			var cell = segments[s];
			if ( cell.Special == 0 ) continue;
			if ( cell.Special == 4 )
			{
				if ( maker >= makers.Length ) throw new InvalidDataException( "Missing robot maker" );
				makers[maker] = makers[maker] with { Segment = (short)s, Station = (short)station };
				segments[s] = cell with { Generator = maker++, Value = station };
			}
			else if ( cell.Value != station ) segments[s] = cell with { Value = station };
			station++;
		}
		if ( maker != makers.Length ) throw new InvalidDataException( "Unlinked robot maker" );
		Generators = makers;
	}

	Segment ReadSegment( BinaryReader r )
	{
		int mask = r.ReadByte();
		var sides = new Side[6];
		for ( int i = 0; i < 6; i++ )
			sides[i] = new( (mask & (1 << i)) != 0 ? r.ReadInt16() : -1, -1, 0, 0, default, default );
		var vertices = new short[8];
		for ( int i = 0; i < 8; i++ ) vertices[i] = r.ReadInt16();
		int special = 0, generator = -1, value = 0;
		if ( (mask & 64) != 0 ) (special, generator, value) = (r.ReadByte(), r.ReadSByte(), r.ReadInt16());
		float light = r.ReadUInt16() / 4096f;
		int walls = r.ReadByte();
		for ( int i = 0; i < 6; i++ )
			if ( (walls & (1 << i)) != 0 && r.ReadByte() is byte wall && wall != 255 )
				sides[i] = sides[i] with { Wall = wall };
		for ( int i = 0; i < 6; i++ )
		{
			var side = sides[i];
			if ( side.Child < -2 || side.Child >= Segments.Length ) throw new InvalidDataException( "Invalid neighbor" );
			sides[i] = side with { Planes = BuildPlanes( vertices, i, side.Child ) };
			if ( side.Child != -1 && side.Wall == -1 ) continue;
			int texture = r.ReadUInt16(), overlay = (texture & 32768) != 0 ? r.ReadUInt16() : 0;
			var uv = new Uvl[4];
			for ( int j = 0; j < 4; j++ ) uv[j] = new( r.ReadInt16() / 2048f, r.ReadInt16() / 2048f, r.ReadUInt16() / 32768f );
			sides[i] = sides[i] with { Texture = texture & 32767, Overlay = overlay, Corners = uv };
		}
		return new( vertices, sides, special, generator, value, light );
	}
}
