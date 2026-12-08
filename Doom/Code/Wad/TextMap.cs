using System;
using System.Globalization;
using System.Text;

namespace Doom.Wad;

internal sealed class TextMap
{
	public Vertex[] Vertices { get; private set; }
	public List<Linedef> Linedefs { get; } = [];
	public List<Sidedef> Sidedefs { get; } = [];
	public List<Sector> Sectors { get; } = [];
	public List<Thing> Things { get; } = [];

	internal static TextMap Read( Lump lump )
	{
		var tokens = new Tokens( Encoding.UTF8.GetString( lump.ReadAllBytes() ).TrimStart( '\uFEFF' ) );
		var map = new TextMap();
		var vertices = new List<Vertex>();
		var fields = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		bool classic = false, extended = false;
		while ( tokens.Next() is { } name )
		{
			var op = tokens.Next();
			if ( op == "=" )
			{
				var value = tokens.Next();
				if ( tokens.Next() != ";" ) throw Invalid( name );
				if ( name.Equals( "namespace", StringComparison.OrdinalIgnoreCase ) )
				{
					classic = string.Equals( value, "doom", StringComparison.OrdinalIgnoreCase );
					extended = string.Equals( value, "zdoom", StringComparison.OrdinalIgnoreCase );
				}
				continue;
			}
			if ( op != "{" ) throw Invalid( name );
			fields.Clear();
			while ( true )
			{
				var key = tokens.Next();
				if ( key == "}" ) break;
				if ( key is null || tokens.Next() != "=" || tokens.Next() is not { } value || tokens.Next() != ";" )
					throw Invalid( name );
				fields[key] = value;
			}
			switch ( name.ToLowerInvariant() )
			{
				case "vertex": vertices.Add( new( Number( "x" ), Number( "y" ) ) ); break;
				case "thing":
					var flags = ThingFlags.None;
					if ( Flag( "skill1" ) || Flag( "skill2" ) ) flags |= ThingFlags.Easy;
					if ( Flag( "skill3" ) ) flags |= ThingFlags.Medium;
					if ( Flag( "skill4" ) || Flag( "skill5" ) ) flags |= ThingFlags.Hard;
					if ( Flag( "ambush" ) ) flags |= ThingFlags.Ambush;
					if ( !Flag( "single" ) ) flags |= ThingFlags.MultiplayerOnly;
					map.Things.Add( new( Number( "x" ), Number( "y" ), Signed( "angle" ), Unsigned( "type" ), flags, Number( "height" ) ) );
					break;
				case "sector":
					var sector = new Sector( Signed( "heightfloor" ), Signed( "heightceiling" ), Texture( "texturefloor" ),
						Texture( "textureceiling" ), Signed( "lightlevel", 160 ), classic || extended ? Unsigned( "special" ) : (ushort)0, Unsigned( "id" ) );
					map.Sectors.Add( extended ? MapData.ExtendedSector( sector ) : sector );
					break;
				case "sidedef":
					map.Sidedefs.Add( new( Signed( "offsetx" ), Signed( "offsety" ), Texture( "texturetop" ),
						Texture( "texturebottom" ), Texture( "texturemiddle" ), Unsigned( "sector" ) ) );
					break;
				case "linedef":
					var lineFlags = LinedefFlags.None;
					if ( Flag( "blocking" ) ) lineFlags |= LinedefFlags.Impassable;
					if ( Flag( "blockmonsters" ) ) lineFlags |= LinedefFlags.BlockMonsters;
					if ( Flag( "twosided" ) ) lineFlags |= LinedefFlags.TwoSided;
					if ( Flag( "dontpegtop" ) ) lineFlags |= LinedefFlags.DontPegTop;
					if ( Flag( "dontpegbottom" ) ) lineFlags |= LinedefFlags.DontPegBottom;
					if ( Flag( "blocksound" ) ) lineFlags |= LinedefFlags.BlockSound;
					if ( Flag( "passuse" ) ) lineFlags |= LinedefFlags.PassUse;
					int back = Integer( "sideback", -1 );
					ushort special = classic ? Unsigned( "special" ) : extended ? MapData.ExtendedLineSpecial( Integer( "special" ),
						Flag( "playeruse" ) ? 1 : Flag( "playercross" ) ? 0 : -1 ) : (ushort)0;
					map.Linedefs.Add( new( Unsigned( "v1" ), Unsigned( "v2" ), lineFlags, special,
						classic ? Unsigned( "arg0" ) : (ushort)0, Unsigned( "sidefront" ), back == -1 ? Linedef.NoSidedef : checked((ushort)back) ) { Id = Integer( "id" ) } );
					break;
			}
		}
		map.Vertices = vertices.ToArray();
		if ( map.Linedefs.Any( l => l.StartVertex >= vertices.Count || l.EndVertex >= vertices.Count || l.RightSidedef >= map.Sidedefs.Count
			|| (l.LeftSidedef != Linedef.NoSidedef && l.LeftSidedef >= map.Sidedefs.Count) ) || map.Sidedefs.Any( s => s.Sector >= map.Sectors.Count ) )
			throw Invalid( "geometry index" );
		return map;

		InvalidDataException Invalid( string field ) => new( $"{lump.Wad.Name}: invalid TEXTMAP {field}." );
		bool Flag( string key ) => string.Equals( fields.GetValueOrDefault( key ), "true", StringComparison.OrdinalIgnoreCase );
		string Texture( string key ) => fields.GetValueOrDefault( key, "-" ).ToUpperInvariant();
		float Number( string key ) => !fields.TryGetValue( key, out var s ) ? 0 :
			float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out var f ) && float.IsFinite( f ) ? f : throw Invalid( key );
		int Integer( string key, int fallback = 0 )
		{
			if ( !fields.TryGetValue( key, out var s ) ) return fallback;
			if ( s.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) )
				return int.TryParse( s.AsSpan( 2 ), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var hex ) ? hex : throw Invalid( key );
			if ( s.Length > 1 && s[0] == '0' ) return Convert.ToInt32( s, 8 );
			return int.TryParse( s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i ) ? i : throw Invalid( key );
		}
		short Signed( string key, int fallback = 0 ) => checked((short)Integer( key, fallback ));
		ushort Unsigned( string key ) => checked((ushort)Integer( key ));
	}
}
