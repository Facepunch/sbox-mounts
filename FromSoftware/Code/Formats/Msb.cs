using System;
using Numerics = System.Numerics;

namespace FromSoftware;

/// <summary>
/// MSB, which lists the models a map uses, where each one is placed and where light was captured.
/// </summary>
static class Msb
{
	public enum PartType { MapPiece = 0, Object = 1, Enemy = 2, Player = 4, Collision = 5, SceneObject = 9, SceneEnemy = 10, Connection = 11 }

	/// <summary>
	/// What collision is for. The other kinds only concern the camera, or tell where someone is. Below deep drops
	/// there are two planes: one that stops the camera, and below it one that kills.
	/// </summary>
	public enum CollisionKind { None = 0, Ground = 8, KillAlone = 14, Kill = 15 }

	/// <summary>
	/// Something placed on the map. Scripts know it by <paramref name="Entity"/>. It is in the groups <paramref name="Drawn"/>, and from ground
	/// the groups <paramref name="Shown"/> are seen, in the light of a <paramref name="Capture"/>, by its place in their list, or -1.
	/// </summary>
	public readonly record struct Part( PartType Type, string Name, string Model, PartLight Light, bool CastsShadow, int Entity, CollisionKind Kind, DrawGroups Drawn, DrawGroups Shown, int Capture, Numerics.Vector3 Position, Numerics.Vector3 Rotation, Numerics.Vector3 Scale )
	{
		public Transform Transform => new(
			Space.Position( Position ),
			Space.Rotation( Space.Euler( Rotation * (MathF.PI / 180) ) ),
			new Vector3( Scale.Z, Scale.X, Scale.Y ) );
	}

	/// <summary>A place where the light around it was captured, and the number of the cube maps with it.</summary>
	public readonly record struct Capture( int Number, Numerics.Vector3 Position );

	/// <summary>A light that does not move, and its row in the table of lamps.</summary>
	public readonly record struct Lamp( int Row, Numerics.Vector3 Position );

	/// <summary>An effect like fire or fog, and its number.</summary>
	public readonly record struct Effect( int Number, Numerics.Vector3 Position );

	/// <summary>Something people can do with a part, and its row in the table of actions, or -1 for that with the number of the object.</summary>
	public readonly record struct Use( string Part, int Action );

	/// <summary>Ground from which another map is seen, and the groups of that one.</summary>
	public readonly record struct Link( string Part, int Area, int Block, DrawGroups Shown );

	/// <summary>Everything that is read from a map.</summary>
	public readonly record struct Contents( List<Part> Parts, List<Capture> Captures, List<Lamp> Lamps, List<Effect> Effects, List<Use> Uses, List<Link> Links );

	const int LampEvent = 0, EffectEvent = 2, UseEvent = 7, CaptureEvent = 11;

	public static Contents Read( ArchiveData data )
	{
		string[] models = [];
		long[] events = [], points = [], places = [];
		var parts = new List<Part>();

		long section = 0;
		for ( var guard = 0; guard < 16; guard++ )
		{
			var name = data.String( data.UInt32( section + 0x04 ), data.Length );
			int count = data.Int32( section + 0x08 );
			if ( count is < 1 or > 1 << 16 ) throw new InvalidDataException( $"Invalid MSB section {name}" );

			// The last offset is the next section rather than an entry
			var entries = new long[count - 1];
			for ( var i = 0; i < entries.Length; i++ ) entries[i] = data.UInt32( section + 0x0C + i * 4L );

			if ( name == "MODEL_PARAM_ST" )
				models = entries.Select( x => data.String( x + data.UInt32( x ), data.Length ) ).ToArray();
			else if ( name == "PARTS_PARAM_ST" )
				foreach ( var entry in places = entries ) ReadPart( data, entry, entries, models, parts );
			else if ( name == "EVENT_PARAM_ST" ) events = entries;
			else if ( name == "POINT_PARAM_ST" ) points = entries;

			section = data.UInt32( section + 0x0C + entries.Length * 4L );
			if ( section == 0 ) break;
		}

		return new( parts, ReadCaptures( data, events, points ), [.. ReadPlaced( data, events, points, LampEvent ).Select( x => new Lamp( x.Number, x.Position ) )],
			[.. ReadPlaced( data, events, points, EffectEvent ).Select( x => new Effect( x.Number, x.Position ) )], ReadUses( data, events, places ), ReadLinks( data, places ) );
	}

	/// <summary>Events of one type that start with a number, and where they are.</summary>
	static List<(int Number, Numerics.Vector3 Position)> ReadPlaced( ArchiveData data, long[] events, long[] points, int type )
	{
		var placed = new List<(int, Numerics.Vector3)>();
		foreach ( var entry in events )
		{
			if ( data.Int32( entry + 0x08 ) != type ) continue;
			var point = data.Int32( entry + data.UInt32( entry + 0x10 ) + 0x04 );
			if ( (uint)point < (uint)points.Length ) placed.Add( (data.Int32( entry + data.UInt32( entry + 0x14 ) ), data.Vector3( points[point] + 0x10 )) );
		}

		return placed;
	}

	static List<Use> ReadUses( ArchiveData data, long[] events, long[] places )
	{
		var uses = new List<Use>();
		foreach ( var entry in events )
		{
			if ( data.Int32( entry + 0x08 ) != UseEvent ) continue;
			var own = entry + data.UInt32( entry + 0x14 );
			var part = data.Int32( own + 0x04 );
			if ( (uint)part < (uint)places.Length ) uses.Add( new Use( data.String( places[part] + data.UInt32( places[part] ), data.Length ), data.Int16( own + 0x08 ) ) );
		}

		return uses;
	}

	/// <summary>What connects two maps names its ground by the place that has among all collision.</summary>
	static List<Link> ReadLinks( ArchiveData data, long[] places )
	{
		var grounds = places.Where( x => data.Int32( x + 0x04 ) == (int)PartType.Collision ).ToArray();
		var links = new List<Link>();
		foreach ( var entry in places )
		{
			if ( data.Int32( entry + 0x04 ) != (int)PartType.Connection ) continue;
			var own = entry + data.UInt32( entry + 0x5C );
			var ground = data.Int32( own );
			if ( (uint)ground < (uint)grounds.Length ) links.Add( new Link( data.String( grounds[ground] + data.UInt32( grounds[ground] ), data.Length ), data.Byte( own + 0x04 ), data.Byte( own + 0x05 ), DrawGroups.Read( data, entry + 0x48 ) ) );
		}

		return links;
	}

	static List<Capture> ReadCaptures( ArchiveData data, long[] events, long[] points )
	{
		var captures = new List<Capture>();
		foreach ( var entry in events )
		{
			if ( data.Int32( entry + 0x08 ) != CaptureEvent ) continue;
			var common = entry + data.UInt32( entry + 0x10 );
			var point = data.Int32( common + 0x04 );
			if ( (uint)point < (uint)points.Length ) captures.Add( new Capture( data.Int32( common + 0x08 ), data.Vector3( points[point] + 0x10 ) ) );
		}

		return captures;
	}

	static void ReadPart( ArchiveData data, long entry, long[] places, string[] models, List<Part> parts )
	{
		var model = data.Int32( entry + 0x0C );
		if ( (uint)model >= (uint)models.Length ) return;

		// Settings every part has in common: its event number, then the rows of the light tables
		var common = entry + data.UInt32( entry + 0x58 );
		var light = new PartLight( data.Byte( common + 4 ), data.Byte( common + 5 ), data.Byte( common + 6 ), data.Byte( common + 8 ), data.Byte( common + 10 ), data.Byte( common + 11 ) );

		// Settings only this type of part has
		var type = (PartType)data.Int32( entry + 0x04 );
		var own = entry + data.UInt32( entry + 0x5C );
		var kind = type == PartType.Collision ? (CollisionKind)data.Byte( own ) : default;
		var capture = type == PartType.Collision ? data.Int16( own + 0x02 ) : -1;

		// Objects are also seen whenever the ground or building they belong to is, and most are in no group of their own
		var drawn = DrawGroups.Read( data, entry + 0x38 );
		if ( type == PartType.Object )
		{
			var owner = data.Int32( own + 0x04 );
			if ( (uint)owner < (uint)places.Length ) drawn |= DrawGroups.Read( data, places[owner] + 0x38 );
			if ( drawn.IsEmpty ) drawn = DrawGroups.All;
		}

		parts.Add( new Part( type, data.String( entry + data.UInt32( entry ), data.Length ), models[model], light, data.Byte( common + 0x0F ) != 0, data.Int32( common ), kind, drawn, DrawGroups.Read( data, entry + 0x48 ), capture,
			data.Vector3( entry + 0x14 ), data.Vector3( entry + 0x20 ), data.Vector3( entry + 0x2C ) ) );
	}
}
