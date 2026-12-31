using System;
using System.Globalization;
using System.Text;

namespace SithEngine.Sith;

public sealed record JklMaterialEntry( string Name, float XTile, float YTile );

public sealed record JklAdjoin( uint Flags, int MirrorSurface, float Distance );

public sealed class JklSurface
{
	public int Index { get; init; }
	public int MaterialIndex { get; init; }
	public uint SurfaceFlags { get; init; }
	public uint FaceFlags { get; init; }
	public int GeometryMode { get; init; }
	public int LightingMode { get; init; }
	public int TextureMode { get; init; }
	public int AdjoinIndex { get; init; }
	public float ExtraLight { get; init; }
	public int[] VertexIndices { get; init; } = [];
	public int[] UvIndices { get; init; } = [];
	public float[] Intensities { get; init; } = [];
	public Vector3 Normal { get; set; }
}

public sealed class JklSector
{
	public int Index { get; init; }
	public uint Flags { get; set; }
	public float AmbientLight { get; set; }
	public float ExtraLight { get; set; }
	public int ColormapIndex { get; set; }
	public Vector3 Tint { get; set; }
	public Vector3 Center { get; set; }
	public string AmbientSound { get; set; }
	public float AmbientVolume { get; set; }
	public int FirstSurface { get; set; }
	public int SurfaceCount { get; set; }
}

public sealed class JklTemplate
{
	public string Name { get; init; } = string.Empty;
	public string BasedOn { get; init; } = "none";
	public Dictionary<string, string> Params { get; } = new( StringComparer.OrdinalIgnoreCase );
}

public readonly record struct JklThingFrame( Vector3 Position, Vector3 Rotation );

public sealed class JklCog
{
	public int Index { get; init; }
	public string ScriptName { get; init; } = string.Empty;
	public string[] Args { get; init; } = [];
}

public sealed class JklThing
{
	public int Index { get; init; }
	public string TemplateName { get; init; } = string.Empty;
	public string Name { get; init; } = string.Empty;
	public Vector3 Position { get; init; }
	public Vector3 Rotation { get; init; }
	public int SectorIndex { get; init; }
	public string Type { get; set; } = string.Empty;
	public string Model3d { get; set; } = string.Empty;
	public string Cog { get; set; } = string.Empty;
	public string SoundClass { get; set; } = string.Empty;
	public string AiClass { get; set; } = string.Empty;
	public string Puppet { get; set; } = string.Empty;
	public float Health { get; set; }
	public Vector3 AngVel { get; set; }
	public uint ThingFlags { get; set; }
	public int Collide { get; set; }
	public float Light { get; set; }
	public float Respawn { get; set; }
	public List<JklThingFrame> Frames { get; } = [];
}

/// <summary>Clean-room parser for Sith Engine ASCII .JKL level files.</summary>
public sealed class JklWorld
{
	public float Gravity { get; private set; } = 4.0f;
	public float CeilingSkyZ { get; private set; }
	public float HorizonDistance { get; private set; }
	public float HorizonPixelsPerRev { get; private set; }
	public Vector2 HorizonSkyOffset { get; private set; }
	public Vector2 CeilingSkyOffset { get; private set; }

	public JklMaterialEntry[] Materials { get; private set; } = [];
	public string[] Colormaps { get; private set; } = [];
	public Vector3[] Vertices { get; private set; } = [];
	public Vector2[] TexCoords { get; private set; } = [];
	public JklAdjoin[] Adjoins { get; private set; } = [];
	public JklSurface[] Surfaces { get; private set; } = [];
	public JklSector[] Sectors { get; private set; } = [];
	public Dictionary<string, JklTemplate> Templates { get; } = new( StringComparer.OrdinalIgnoreCase );
	public List<JklCog> Cogs { get; } = [];
	public List<JklThing> Things { get; } = [];

	public static JklWorld Parse( byte[] data, string name = null )
	{
		ArgumentNullException.ThrowIfNull( data );

		var lines = new List<string>();
		using ( var reader = new StreamReader( new MemoryStream( data, writable: false ), Encoding.ASCII ) )
		{
			while ( reader.ReadLine() is { } raw )
			{
				int commentIdx = raw.IndexOf( '#' );
				var clean = (commentIdx >= 0 ? raw[..commentIdx] : raw).Trim();
				if ( clean.Length > 0 )
					lines.Add( clean );
			}
		}

		var world = new JklWorld();
		int cursor = 0;

		while ( cursor < lines.Count )
		{
			var line = lines[cursor++];
			if ( !line.StartsWith( "SECTION:", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var section = line["SECTION:".Length..].Trim().ToUpperInvariant();
			switch ( section )
			{
				case "HEADER":
					world.ParseHeader( lines, ref cursor );
					break;
				case "MATERIALS":
					world.Materials = ParseMaterials( lines, ref cursor );
					break;
				case "GEORESOURCE":
					world.ParseGeoresource( lines, ref cursor );
					break;
				case "SECTORS":
					world.Sectors = ParseSectors( lines, ref cursor );
					break;
				case "TEMPLATES":
					world.ParseTemplates( lines, ref cursor );
					break;
				case "COGS":
					world.ParseCogs( lines, ref cursor );
					break;
				case "THINGS":
					world.ParseThings( lines, ref cursor );
					break;
			}
		}

		return world;
	}

	private void ParseHeader( List<string> lines, ref int cursor )
	{
		while ( cursor < lines.Count && !IsSection( lines[cursor] ) )
		{
			var t = SplitWhitespace( lines[cursor++] );
			if ( t.Length >= 3 && t[0].Equals( "World", StringComparison.OrdinalIgnoreCase ) && t[1].Equals( "Gravity", StringComparison.OrdinalIgnoreCase ) )
				Gravity = ParseFloat( t[2] );
			else if ( t.Length >= 4 && t[0].Equals( "Ceiling", StringComparison.OrdinalIgnoreCase ) && t[1].Equals( "Sky", StringComparison.OrdinalIgnoreCase ) && t[2].Equals( "Z", StringComparison.OrdinalIgnoreCase ) )
				CeilingSkyZ = ParseFloat( t[3] );
			else if ( t.Length >= 3 && t[0].Equals( "Horizon", StringComparison.OrdinalIgnoreCase ) && t[1].Equals( "Distance", StringComparison.OrdinalIgnoreCase ) )
				HorizonDistance = ParseFloat( t[2] );
			else if ( t.Length >= 5 && t[0].Equals( "Horizon", StringComparison.OrdinalIgnoreCase ) && t[1].Equals( "Pixels", StringComparison.OrdinalIgnoreCase ) )
				HorizonPixelsPerRev = ParseFloat( t[4] );
			else if ( t.Length >= 5 && t[0].Equals( "Horizon", StringComparison.OrdinalIgnoreCase ) && t[2].Equals( "Offset", StringComparison.OrdinalIgnoreCase ) )
				HorizonSkyOffset = new Vector2( ParseFloat( t[3] ), ParseFloat( t[4] ) );
			else if ( t.Length >= 5 && t[0].Equals( "Ceiling", StringComparison.OrdinalIgnoreCase ) && t[2].Equals( "Offset", StringComparison.OrdinalIgnoreCase ) )
				CeilingSkyOffset = new Vector2( ParseFloat( t[3] ), ParseFloat( t[4] ) );
		}
	}

	private static JklMaterialEntry[] ParseMaterials( List<string> lines, ref int cursor )
	{
		if ( cursor >= lines.Count || IsSection( lines[cursor] ) )
			return [];

		var hdr = SplitWhitespace( lines[cursor] );
		if ( hdr.Length < 3 || !hdr[1].Equals( "materials", StringComparison.OrdinalIgnoreCase ) )
			return [];

		int count = Math.Max( 0, ParseInt( hdr[2] ) );
		cursor++;

		var result = new JklMaterialEntry[count];
		while ( cursor < lines.Count && !IsSection( lines[cursor] ) )
		{
			var row = SplitWhitespace( lines[cursor++] );
			if ( row.Length >= 2 && TryParseIndexPrefix( row[0], out int idx ) && (uint)idx < count )
			{
				float xt = row.Length >= 3 ? ParseFloat( row[2] ) : 1f;
				float yt = row.Length >= 4 ? ParseFloat( row[3] ) : 1f;
				result[idx] = new JklMaterialEntry( row[1], xt, yt );
			}
		}

		return result;
	}

	private void ParseGeoresource( List<string> lines, ref int cursor )
	{
		while ( cursor < lines.Count && !IsSection( lines[cursor] ) )
		{
			var t = SplitWhitespace( lines[cursor] );
			if ( t.Length >= 3 && t[0].Equals( "World", StringComparison.OrdinalIgnoreCase ) && t[1].Equals( "Colormaps", StringComparison.OrdinalIgnoreCase ) )
			{
				int count = Math.Max( 0, ParseInt( t[2] ) );
				cursor++;
				Colormaps = new string[count];
				for ( int i = 0; i < count && cursor < lines.Count && !IsSection( lines[cursor] ); i++ )
				{
					var row = SplitWhitespace( lines[cursor++] );
					if ( row.Length >= 2 && TryParseIndexPrefix( row[0], out int idx ) && (uint)idx < count )
						Colormaps[idx] = row[1];
				}
			}
			else if ( t.Length >= 3 && t[0].Equals( "World", StringComparison.OrdinalIgnoreCase ) && t[1].Equals( "vertices", StringComparison.OrdinalIgnoreCase ) )
			{
				int count = Math.Max( 0, ParseInt( t[2] ) );
				cursor++;
				Vertices = new Vector3[count];
				for ( int i = 0; i < count && cursor < lines.Count && !IsSection( lines[cursor] ); i++ )
				{
					var row = SplitWhitespace( lines[cursor++] );
					if ( row.Length >= 4 && TryParseIndexPrefix( row[0], out int idx ) && (uint)idx < count )
						Vertices[idx] = new Vector3( ParseFloat( row[1] ), ParseFloat( row[2] ), ParseFloat( row[3] ) );
				}
			}
			else if ( t.Length >= 4 && t[0].Equals( "World", StringComparison.OrdinalIgnoreCase ) && t[1].Equals( "texture", StringComparison.OrdinalIgnoreCase ) )
			{
				int count = Math.Max( 0, ParseInt( t[3] ) );
				cursor++;
				TexCoords = new Vector2[count];
				for ( int i = 0; i < count && cursor < lines.Count && !IsSection( lines[cursor] ); i++ )
				{
					var row = SplitWhitespace( lines[cursor++] );
					if ( row.Length >= 3 && TryParseIndexPrefix( row[0], out int idx ) && (uint)idx < count )
						TexCoords[idx] = new Vector2( ParseFloat( row[1] ), ParseFloat( row[2] ) );
				}
			}
			else if ( t.Length >= 3 && t[0].Equals( "World", StringComparison.OrdinalIgnoreCase ) && t[1].Equals( "adjoins", StringComparison.OrdinalIgnoreCase ) )
			{
				int count = Math.Max( 0, ParseInt( t[2] ) );
				cursor++;
				Adjoins = new JklAdjoin[count];
				for ( int i = 0; i < count && cursor < lines.Count && !IsSection( lines[cursor] ); i++ )
				{
					var row = SplitWhitespace( lines[cursor++] );
					if ( row.Length >= 4 && TryParseIndexPrefix( row[0], out int idx ) && (uint)idx < count )
						Adjoins[idx] = new JklAdjoin( ParseHex( row[1] ), ParseInt( row[2] ), ParseFloat( row[3] ) );
				}
			}
			else if ( t.Length >= 3 && t[0].Equals( "World", StringComparison.OrdinalIgnoreCase ) && t[1].Equals( "surfaces", StringComparison.OrdinalIgnoreCase ) )
			{
				int count = Math.Max( 0, ParseInt( t[2] ) );
				cursor++;
				Surfaces = new JklSurface[count];
				for ( int i = 0; i < count && cursor < lines.Count && !IsSection( lines[cursor] ); i++ )
				{
					var surf = ParseSurface( lines[cursor++] );
					if ( (uint)surf.Index < count )
						Surfaces[surf.Index] = surf;
				}

				for ( int i = 0; i < count && cursor < lines.Count && !IsSection( lines[cursor] ); i++ )
				{
					var row = SplitWhitespace( lines[cursor++] );
					if ( row.Length >= 4 && TryParseIndexPrefix( row[0], out int idx ) && (uint)idx < count && Surfaces[idx] is not null )
						Surfaces[idx].Normal = new Vector3( ParseFloat( row[1] ), ParseFloat( row[2] ), ParseFloat( row[3] ) );
				}
			}
			else
			{
				cursor++;
			}
		}
	}

	private static JklSurface ParseSurface( string line )
	{
		var tokens = line.Split( [' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries );
		if ( tokens.Length < 10 )
			return new JklSurface();

		TryParseIndexPrefix( tokens[0], out int idx );
		int matIdx = ParseInt( tokens[1] );
		uint surfFlags = ParseHex( tokens[2] );
		uint faceFlags = ParseHex( tokens[3] );
		int geoMode = ParseInt( tokens[4] );
		int lightMode = ParseInt( tokens[5] );
		int texMode = ParseInt( tokens[6] );
		int adjoinIdx = ParseInt( tokens[7] );
		float extraLight = ParseFloat( tokens[8] );
		int nVerts = Math.Max( 0, ParseInt( tokens[9] ) );

		var vIdx = new int[nVerts];
		var tvIdx = new int[nVerts];
		var intensities = new float[nVerts];

		int rem = tokens.Length - 10;
		bool hasPairs = nVerts > 0 && rem >= nVerts * 3;
		int intenStart = 10 + (hasPairs ? nVerts * 2 : nVerts);

		for ( int i = 0; i < nVerts; i++ )
		{
			if ( hasPairs )
			{
				vIdx[i] = ParseInt( tokens[10 + i * 2] );
				tvIdx[i] = ParseInt( tokens[10 + i * 2 + 1] );
			}
			else if ( 10 + i < tokens.Length )
			{
				vIdx[i] = ParseInt( tokens[10 + i] );
				tvIdx[i] = -1;
			}

			int remInten = tokens.Length - intenStart;
			if ( remInten >= nVerts * 4 )
				intensities[i] = ParseFloat( tokens[intenStart + i * 4] );
			else if ( intenStart + i < tokens.Length )
				intensities[i] = ParseFloat( tokens[intenStart + i] );
		}

		return new JklSurface
		{
			Index = idx,
			MaterialIndex = matIdx,
			SurfaceFlags = surfFlags,
			FaceFlags = faceFlags,
			GeometryMode = geoMode,
			LightingMode = lightMode,
			TextureMode = texMode,
			AdjoinIndex = adjoinIdx,
			ExtraLight = extraLight,
			VertexIndices = vIdx,
			UvIndices = tvIdx,
			Intensities = intensities
		};
	}

	private static JklSector[] ParseSectors( List<string> lines, ref int cursor )
	{
		if ( cursor >= lines.Count || IsSection( lines[cursor] ) )
			return [];

		var hdr = SplitWhitespace( lines[cursor] );
		if ( hdr.Length < 3 || !hdr[1].Equals( "sectors", StringComparison.OrdinalIgnoreCase ) )
			return [];

		int count = Math.Max( 0, ParseInt( hdr[2] ) );
		cursor++;

		var sectors = new JklSector[count];
		JklSector current = null;

		while ( cursor < lines.Count && !IsSection( lines[cursor] ) )
		{
			var t = SplitWhitespace( lines[cursor++] );
			if ( t.Length == 0 )
				continue;

			if ( t[0].Equals( "SECTOR", StringComparison.OrdinalIgnoreCase ) && t.Length >= 2 )
			{
				int idx = ParseInt( t[1] );
				current = new JklSector { Index = idx };
				if ( (uint)idx < count )
					sectors[idx] = current;
			}
			else if ( current is null )
			{
				continue;
			}
			else if ( t[0].Equals( "FLAGS", StringComparison.OrdinalIgnoreCase ) && t.Length >= 2 )
			{
				current.Flags = ParseHex( t[1] );
			}
			else if ( t[0].Equals( "AMBIENT", StringComparison.OrdinalIgnoreCase ) && t.Length >= 3 )
			{
				current.AmbientLight = ParseFloat( t[2] );
			}
			else if ( t[0].Equals( "EXTRA", StringComparison.OrdinalIgnoreCase ) && t.Length >= 3 )
			{
				current.ExtraLight = ParseFloat( t[2] );
			}
			else if ( t[0].Equals( "COLORMAP", StringComparison.OrdinalIgnoreCase ) && t.Length >= 2 )
			{
				current.ColormapIndex = ParseInt( t[1] );
			}
			else if ( t[0].Equals( "TINT", StringComparison.OrdinalIgnoreCase ) && t.Length >= 4 )
			{
				current.Tint = new Vector3( ParseFloat( t[1] ), ParseFloat( t[2] ), ParseFloat( t[3] ) );
			}
			else if ( t[0].Equals( "CENTER", StringComparison.OrdinalIgnoreCase ) && t.Length >= 4 )
			{
				current.Center = new Vector3( ParseFloat( t[1] ), ParseFloat( t[2] ), ParseFloat( t[3] ) );
			}
			else if ( t[0].Equals( "SOUND", StringComparison.OrdinalIgnoreCase ) && t.Length >= 2 )
			{
				current.AmbientSound = t[1];
				current.AmbientVolume = t.Length >= 3 ? Math.Clamp( ParseFloat( t[2] ), 0f, 1f ) : 1f;
			}
			else if ( t[0].Equals( "VERTICES", StringComparison.OrdinalIgnoreCase ) && t.Length >= 2 )
			{
				int vCount = Math.Max( 0, ParseInt( t[1] ) );
				cursor = Math.Min( lines.Count, cursor + vCount );
			}
			else if ( t[0].Equals( "SURFACES", StringComparison.OrdinalIgnoreCase ) && t.Length >= 3 )
			{
				current.FirstSurface = ParseInt( t[1] );
				current.SurfaceCount = ParseInt( t[2] );
			}
		}

		return sectors;
	}

	private void ParseTemplates( List<string> lines, ref int cursor )
	{
		while ( cursor < lines.Count && !IsSection( lines[cursor] ) )
		{
			var t = SplitWhitespace( lines[cursor++] );
			if ( t.Length < 2 )
				continue;

			if ( t[0].Equals( "World", StringComparison.OrdinalIgnoreCase ) && t[1].Equals( "templates", StringComparison.OrdinalIgnoreCase ) )
				continue;

			var tpl = new JklTemplate
			{
				Name = t[0],
				BasedOn = t[1]
			};

			for ( int i = 2; i < t.Length; i++ )
			{
				int eq = t[i].IndexOf( '=' );
				if ( eq > 0 )
					tpl.Params[t[i][..eq]] = t[i][(eq + 1)..];
			}

			Templates[tpl.Name] = tpl;
		}
	}

	private void ParseCogs( List<string> lines, ref int cursor )
	{
		while ( cursor < lines.Count && !IsSection( lines[cursor] ) )
		{
			var t = SplitWhitespace( lines[cursor++] );
			if ( t.Length < 2 )
				continue;

			if ( t[0].Equals( "World", StringComparison.OrdinalIgnoreCase ) && t[1].Equals( "cogs", StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( t[0].Equals( "end", StringComparison.OrdinalIgnoreCase ) )
				break;

			if ( !TryParseIndexPrefix( t[0], out int idx ) )
				continue;

			Cogs.Add( new JklCog
			{
				Index = idx,
				ScriptName = t[1],
				Args = t.Length > 2 ? t[2..] : []
			} );
		}
	}

	private void ParseThings( List<string> lines, ref int cursor )
	{
		while ( cursor < lines.Count && !IsSection( lines[cursor] ) )
		{
			var t = SplitWhitespace( lines[cursor++] );
			if ( t.Length < 2 )
				continue;

			if ( t[0].Equals( "World", StringComparison.OrdinalIgnoreCase ) && t[1].Equals( "things", StringComparison.OrdinalIgnoreCase ) )
				continue;

			if ( t.Length < 10 || !TryParseIndexPrefix( t[0], out int idx ) )
				continue;

			var thing = new JklThing
			{
				Index = idx,
				TemplateName = t[1],
				Name = t[2],
				Position = new Vector3( ParseFloat( t[3] ), ParseFloat( t[4] ), ParseFloat( t[5] ) ),
				Rotation = new Vector3( ParseFloat( t[6] ), ParseFloat( t[7] ), ParseFloat( t[8] ) ),
				SectorIndex = ParseInt( t[9] )
			};

			var props = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
			CollectTemplateProps( thing.TemplateName, props, new HashSet<string>( StringComparer.OrdinalIgnoreCase ) );

			for ( int i = 10; i < t.Length; i++ )
			{
				int eq = t[i].IndexOf( '=' );
				if ( eq <= 0 )
					continue;

				var key = t[i][..eq];
				var val = t[i][(eq + 1)..];
				if ( key.Equals( "frame", StringComparison.OrdinalIgnoreCase ) )
				{
					if ( TryParseFrameToken( val, out var frame ) )
						thing.Frames.Add( frame );
				}
				else
				{
					props[key] = val;
				}
			}

			if ( props.TryGetValue( "type", out var type ) )
				thing.Type = type;
			if ( props.TryGetValue( "model3d", out var model3d ) )
				thing.Model3d = model3d;
			if ( props.TryGetValue( "cog", out var cog ) )
				thing.Cog = cog;
			if ( props.TryGetValue( "soundclass", out var soundClass ) )
				thing.SoundClass = soundClass;
			if ( props.TryGetValue( "aiclass", out var aiClass ) )
				thing.AiClass = aiClass;
			if ( props.TryGetValue( "puppet", out var puppet ) )
				thing.Puppet = puppet;
			if ( props.TryGetValue( "health", out var healthStr ) )
				thing.Health = ParseFloat( healthStr );
			if ( props.TryGetValue( "angvel", out var angVelStr ) &&
				TryParseSlashVec3( angVelStr.AsSpan().Trim().TrimStart( '(' ).TrimEnd( ')' ), out var angVel ) )
			{
				thing.AngVel = angVel;
			}
			if ( props.TryGetValue( "thingflags", out var flagsStr ) )
				thing.ThingFlags = ParseHex( flagsStr );
			if ( props.TryGetValue( "collide", out var collideStr ) )
				thing.Collide = ParseInt( collideStr );
			if ( props.TryGetValue( "light", out var lightStr ) )
				thing.Light = ParseFloat( lightStr );
			if ( props.TryGetValue( "respawn", out var respawnStr ) )
				thing.Respawn = ParseFloat( respawnStr );

			Things.Add( thing );
		}
	}

	private static bool TryParseFrameToken( string val, out JklThingFrame frame )
	{
		frame = default;
		var inner = val.AsSpan().Trim().TrimStart( '(' ).TrimEnd( ')' );
		if ( inner.IsEmpty )
			return false;

		int colonIdx = inner.IndexOf( ':' );
		var posSpan = colonIdx >= 0 ? inner[..colonIdx] : inner;
		var rotSpan = colonIdx >= 0 ? inner[(colonIdx + 1)..] : ReadOnlySpan<char>.Empty;

		if ( !TryParseSlashVec3( posSpan, out var pos ) )
			return false;

		Vector3 rot = Vector3.Zero;
		if ( !rotSpan.IsEmpty )
			TryParseSlashVec3( rotSpan, out rot );

		frame = new JklThingFrame( pos, rot );
		return true;
	}

	private static bool TryParseSlashVec3( ReadOnlySpan<char> span, out Vector3 vec )
	{
		vec = Vector3.Zero;
		var str = span.ToString();
		var parts = str.Split( '/' );
		if ( parts.Length < 3 )
			return false;

		vec = new Vector3( ParseFloat( parts[0] ), ParseFloat( parts[1] ), ParseFloat( parts[2] ) );
		return true;
	}

	private void CollectTemplateProps( string templateName, Dictionary<string, string> target, HashSet<string> visited )
	{
		if ( string.IsNullOrWhiteSpace( templateName ) ||
			templateName.Equals( "none", StringComparison.OrdinalIgnoreCase ) ||
			!visited.Add( templateName ) ||
			!Templates.TryGetValue( templateName, out var tpl ) )
		{
			return;
		}

		CollectTemplateProps( tpl.BasedOn, target, visited );
		foreach ( var kv in tpl.Params )
			target[kv.Key] = kv.Value;
	}

	private static bool IsSection( string line ) => line.StartsWith( "SECTION:", StringComparison.OrdinalIgnoreCase );

	private static string[] SplitWhitespace( string line ) => line.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );

	private static bool TryParseIndexPrefix( string token, out int index )
	{
		var span = token.AsSpan().TrimEnd( ':' );
		return int.TryParse( span, NumberStyles.Integer, CultureInfo.InvariantCulture, out index );
	}

	private static int ParseInt( string s ) => int.TryParse( s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v ) ? v : 0;

	private static uint ParseHex( string s )
	{
		if ( s.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) )
			s = s[2..];

		return uint.TryParse( s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint v ) ? v : 0u;
	}

	private static float ParseFloat( string s ) => float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v ) ? v : 0f;
}
