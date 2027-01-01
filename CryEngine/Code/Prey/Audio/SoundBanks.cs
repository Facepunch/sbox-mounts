using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Prey.Archives;
using Prey.Formats;

namespace Prey.Audio;

/// <summary>What a node of the game's sound banks is.</summary>
internal enum NodeKind { Sound = 2, Pick = 5, Switch = 6, Mixer = 7, Layer = 9 }

/// <summary>How what follows the last sound of a series comes in.</summary>
internal enum SeriesStep { AtEnd = 0, Fade = 1, FadeEvenly = 2, AfterPause = 3, FromStart = 5 }

/// <summary>How a sound gets quieter with distance: how far it goes, in metres, and how loud it is on the way.</summary>
internal sealed record Fading( float Reach, float[] Levels )
{
	public const int Steps = 16;
}

/// <summary>A sound, or a choice between or a bunch of others.</summary>
internal sealed class SoundNode
{
	public uint Id { get; init; }
	public NodeKind Kind { get; init; }
	public uint Parent { get; init; }
	public uint[] Children { get; set; } = Array.Empty<uint>();

	/// <summary>The recording it plays, for a sound.</summary>
	public uint Media { get; init; }

	/// <summary>Its own changes to loudness, in decibels, and pitch, in hundredths of a semitone, with how far those may be off.</summary>
	public float Volume { get; init; }
	public float Pitch { get; init; }
	public (float Least, float Most) VolumeRange { get; init; }
	public (float Least, float Most) PitchRange { get; init; }

	/// <summary>How much of the highs are taken out, of 100.</summary>
	public float Muffled { get; init; }
	public float Delay { get; init; }

	/// <summary>It goes on until it's told to stop.</summary>
	public bool Endless { get; init; }

	public uint Fading { get; init; }

	/// <summary>For a choice that keeps choosing: what's between one and the next, and for how long in seconds.</summary>
	public SeriesStep Step { get; set; }
	public float StepTime { get; set; }
	public bool Series { get; set; }

	/// <summary>For a switch: what it goes by, and which children go with what.</summary>
	public uint Group { get; set; }
	public uint Default { get; set; }
	public Dictionary<uint, uint[]> Cases { get; set; }
}

/// <summary>What an event has happen.</summary>
internal enum CueKind { Play, Stop, Switch }

internal sealed record Cue( CueKind Kind, uint Target )
{
	public uint Value { get; init; }
	public float Delay { get; init; }
	public float Fade { get; init; }

	/// <summary>How likely it is to happen, of 1.</summary>
	public float Chance { get; init; } = 1;
}

/// <summary>The Typhon's and the robots' sound banks: which recordings there are, and what plays them when. Any thread.</summary>
internal sealed class SoundBanks
{
	const string Folder = "Sounds/wwise/PC/";
	static readonly string[] Names = { "Mimic", "Phantom", "Nightmare", "Poltergeist", "Weaver", "Telepath", "Technopath", "Cystoid", "Apex", "Arboretum", "Operator_Military", "Ark_Global", "SimLab", "Psychotronics", "CrewFacilities", "Humans", "Player", "ShuttleBay" };

	/// <summary>Where what people and robots say is. Their recordings are files by themselves.</summary>
	const string Speech = Folder + "English(US)/";

	/// <summary>Where the game lists what it calls these sounds.</summary>
	static readonly string[] Lists = { "creature_mimic", "creature_phantom", "creature_nightmare", "creature_poltergeist", "creature_weaver", "creature_telepath", "creature_cystoid", "gamemode/campaign/creature_technopath", "gamemode/campaign/creature_weaver", "apex", "creature_humans", "player", "userinterface" };

	/// <summary>And what a few doors are called in.</summary>
	static readonly string[] More = { "arkglobal", "levels/simulationlabs/simlab", "levels/psychotronics/psychotronics", "levels/crewfacilities/crewfacilities", "levels/arboretum/arboretum", "levels/shuttlebay/shuttlebay" };

	readonly GameFiles files;
	readonly Dictionary<uint, SoundNode> nodes = new();
	readonly Dictionary<uint, Fading> fadings = new();
	readonly Dictionary<uint, (string Bank, long At, int Size)> media = new();
	readonly Dictionary<uint, Cue[]> events = new();
	readonly Dictionary<string, string> aliases = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>Every sound the game has a name for, by bank.</summary>
	public IReadOnlyList<(string Bank, string Event)> Known => known;
	readonly List<(string Bank, string Event)> known = new();

	public SoundBanks( GameFiles files )
	{
		this.files = files;
		var actions = new Dictionary<uint, Cue>();
		var lists = new List<(uint Event, uint[] Actions, string Bank)>();
		foreach ( var name in Names )
		{
			try
			{
				ReadBank( $"{Folder}{name}.bnk", name, actions, lists );
			}
			catch ( Exception )
			{
				// The others may still do
			}
		}
		foreach ( ulong voice in RobotLines.Voices.Concat( PersonLines.Voices ) )
		{
			try
			{
				ReadBank( $"{Speech}Voice_{voice:X16}.bnk", "", actions, lists );
			}
			catch ( Exception )
			{
				// It's a quiet one, then
			}
		}

		var bankOf = new Dictionary<uint, string>();
		foreach ( var (id, does, bank) in lists )
		{
			events[id] = does.Where( actions.ContainsKey ).Select( x => actions[x] ).ToArray();
			bankOf[id] = bank;
		}

		foreach ( var list in Lists )
		{
			if ( files.Read( $"libs/gameaudio/{list}.xml" ) is { } data )
				ReadNames( CryXml.Read( data ) );
		}
		foreach ( var name in aliases.Values.Distinct( StringComparer.OrdinalIgnoreCase ) )
		{
			if ( bankOf.TryGetValue( Hash( name ), out var bank ) )
				known.Add( (bank, name) );
		}
		foreach ( var list in More )
		{
			if ( files.Read( $"libs/gameaudio/{list}.xml" ) is { } data )
				ReadNames( CryXml.Read( data ), true );
		}
	}

	/// <param name="only">Leaves alone what has been named already.</param>
	void ReadNames( CryXml element, bool only = false )
	{
		if ( element.Tag.Equals( "ATLTrigger", StringComparison.OrdinalIgnoreCase ) && element["atl_name"] is { } name && element.Child( "WwiseEvent" )?["wwise_name"] is { } real )
		{
			if ( !only || !aliases.ContainsKey( name ) )
				aliases[name] = real;
		}
		foreach ( var child in element.Children )
			ReadNames( child, only );
	}

	/// <summary>What an event comes to, by the game's name for it. None when it isn't there.</summary>
	public Cue[] Find( string name ) => events.GetValueOrDefault( Hash( aliases.GetValueOrDefault( name, name ) ), Array.Empty<Cue>() );

	public SoundNode Node( uint id ) => nodes.GetValueOrDefault( id );
	public bool HasMedia( uint id ) => media.ContainsKey( id ) || id != 0 && files.Exists( $"{Speech}{id}.wem" );

	/// <summary>How a node gets quieter with distance, as it or the nearest above it says.</summary>
	public Fading FadingOf( SoundNode node )
	{
		for ( int i = 0; node is not null && i < 32; i++, node = Node( node.Parent ) )
		{
			if ( node.Fading != 0 )
				return fadings[node.Fading];
		}
		return null;
	}

	/// <summary>Whether one is, or is anywhere under, another.</summary>
	public bool IsUnder( uint id, uint other )
	{
		for ( int i = 0; id != 0 && i < 32; i++, id = Node( id )?.Parent ?? 0 )
		{
			if ( id == other )
				return true;
		}
		return false;
	}

	/// <summary>All the recordings under a node.</summary>
	public IEnumerable<uint> MediaUnder( uint id, int depth = 0 )
	{
		if ( depth > 16 || Node( id ) is not { } node )
			return Array.Empty<uint>();
		return node.Kind == NodeKind.Sound ? HasMedia( node.Media ) ? new[] { node.Media } : Array.Empty<uint>() : node.Children.SelectMany( x => MediaUnder( x, depth + 1 ) );
	}

	/// <summary>How long it takes to say one of the lines, in seconds, or 0 when that can't be told.</summary>
	public float LengthOf( string line )
	{
		try
		{
			if ( Find( line ).FirstOrDefault( x => x.Kind == CueKind.Play ) is not { } cue || MediaUnder( cue.Target ).FirstOrDefault() is not (> 0 and var id) || media.ContainsKey( id ) )
				return 0;
			var file = files.Read( $"{Speech}{id}.wem" );
			return WwiseAdpcm.Suits( file ) ? WwiseAdpcm.LengthOf( file ) : WwiseVorbis.Decode( file ).Length;
		}
		catch ( Exception )
		{
			return 0;
		}
	}

	/// <summary>A recording, with some of its highs taken out if it's to sound muffled.</summary>
	public WwiseVorbis.Sound Decode( uint id, float muffled = 0 )
	{
		var file = media.TryGetValue( id, out var found ) ? Bank( found.Bank ).AsSpan( (int)found.At, found.Size ).ToArray() : files.Read( $"{Speech}{id}.wem" );
		var sound = WwiseAdpcm.Suits( file ) ? WwiseAdpcm.Decode( file ) : WwiseVorbis.Decode( file );
		return muffled < 5 ? sound : Muffle( sound, 20000 * MathF.Pow( 2, -muffled / 15 ) );
	}

	static WwiseVorbis.Sound Muffle( WwiseVorbis.Sound sound, float above )
	{
		if ( above > sound.Rate * 0.45f )
			return sound;
		// The usual two-pole filter
		float turn = 2 * MathF.PI * above / sound.Rate, cos = MathF.Cos( turn ), alpha = MathF.Sin( turn ) / MathF.Sqrt( 2 ), a0 = 1 + alpha;
		float b1 = (1 - cos) / a0, b0 = b1 / 2, a1 = -2 * cos / a0, a2 = (1 - alpha) / a0;
		float x1 = 0, x2 = 0, y1 = 0, y2 = 0;
		var samples = new short[sound.Samples.Length];
		for ( int i = 0; i < samples.Length; i++ )
		{
			float x = sound.Samples[i], y = b0 * x + b1 * x1 + b0 * x2 - a1 * y1 - a2 * y2;
			(x2, x1, y2, y1) = (x1, x, y1, y);
			samples[i] = (short)Math.Clamp( y, short.MinValue, short.MaxValue );
		}
		return sound with { Samples = samples };
	}

	public static uint Hash( string name )
	{
		uint hash = 2166136261;
		foreach ( char c in name )
			hash = hash * 16777619 ^ char.ToLowerInvariant( c );
		return hash;
	}

	readonly Dictionary<string, WeakReference<byte[]>> whole = new();

	/// <summary>All of a bank. Most are packed, so any part of one takes unpacking all of it: it's kept for as long as there's room.</summary>
	byte[] Bank( string path )
	{
		WeakReference<byte[]> kept;
		lock ( whole )
		{
			if ( !whole.TryGetValue( path, out kept ) )
				whole[path] = kept = new WeakReference<byte[]>( null );
		}
		lock ( kept )
		{
			if ( !kept.TryGetTarget( out var bank ) )
				kept.SetTarget( bank = files.Read( path ) ?? Array.Empty<byte>() );
			return bank;
		}
	}

	void ReadBank( string path, string name, Dictionary<uint, Cue> actions, List<(uint, uint[], string)> lists )
	{
		var bank = Bank( path );
		long length = bank.Length;
		byte[] parts = null, index = null;
		long recordings = 0;
		for ( long at = 0; at + 8 <= length; )
		{
			uint tag = U32( bank, (int)at );
			int size = (int)U32( bank, (int)at + 4 );
			if ( size < 0 )
				break;
			switch ( tag )
			{
				case 0x43524948: // HIRC
					parts = bank.AsSpan( (int)at + 8, size ).ToArray();
					break;
				case 0x58444944: // DIDX
					index = bank.AsSpan( (int)at + 8, size ).ToArray();
					break;
				case 0x41544144: // DATA
					recordings = at + 8;
					break;
			}
			at += 8 + size;
		}
		if ( parts is null )
			return;

		for ( int i = 0; index is not null && i + 12 <= index.Length; i += 12 )
			media[U32( index, i )] = (path, recordings + U32( index, i + 4 ), (int)U32( index, i + 8 ));

		var read = new List<(SoundNode Node, byte[] Tail)>();
		int count = (int)U32( parts, 0 ), from = 4;
		var bodies = new List<(byte Type, byte[] Body)>();
		for ( int i = 0; i < count; i++ )
		{
			int size = (int)U32( parts, from + 1 );
			bodies.Add( (parts[from], parts.AsSpan( from + 5, size ).ToArray()) );
			from += 5 + size;
		}

		foreach ( var (_, body) in bodies.Where( x => x.Type == 14 ) )
			fadings[U32( body, 0 )] = ReadFading( body );
		foreach ( var (type, body) in bodies )
		{
			switch ( type )
			{
				case 2 or 5 or 6 or 7 or 9:
					var (node, rest) = ReadNode( (NodeKind)type, body );
					nodes[node.Id] = node;
					read.Add( (node, rest) );
					break;
				case 3:
					if ( ReadAction( body ) is { } cue )
						actions[U32( body, 0 )] = cue;
					break;
				case 4:
					lists.Add( (U32( body, 0 ), Enumerable.Range( 0, (int)U32( body, 4 ) ).Select( x => U32( body, 8 + x * 4 ) ).ToArray(), name.ToLowerInvariant()) );
					break;
			}
		}
		foreach ( var (node, rest) in read )
			ReadChildren( node, rest );
	}

	static uint U32( byte[] data, int at ) => BinaryPrimitives.ReadUInt32LittleEndian( data.AsSpan( at ) );
	static float F32( byte[] data, int at ) => BinaryPrimitives.ReadSingleLittleEndian( data.AsSpan( at ) );
	static int U16( byte[] data, int at ) => BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( at ) );

	(SoundNode Node, byte[] Tail) ReadNode( NodeKind kind, byte[] body )
	{
		int at = 4;
		uint recording = 0;
		if ( kind == NodeKind.Sound )
		{
			uint plugin = U32( body, 4 );
			recording = U32( body, 9 );
			at = 18;
			if ( (plugin & 15) == 2 && body.Length > 22 )
				at += 4 + (int)U32( body, 18 );
		}

		int effects = body[at + 1];
		at += 2 + (effects > 0 ? 1 + 7 * effects : 0) + 1;
		uint parent = U32( body, at + 4 );
		at += 9;

		int count = body[at];
		var set = new Dictionary<int, int>();
		for ( int i = 0; i < count; i++ )
			set[body[at + 1 + i]] = at + 1 + count + 4 * i;
		at += 1 + 5 * count;
		count = body[at];
		var ranges = new Dictionary<int, (float, float)>();
		for ( int i = 0; i < count; i++ )
			ranges[body[at + 1 + i]] = (F32( body, at + 1 + count + 8 * i ), F32( body, at + 5 + count + 8 * i ));
		at += 1 + 9 * count;

		float Value( int id ) => set.TryGetValue( id, out int where ) ? F32( body, where ) : 0;
		var rest = body.AsSpan( at ).ToArray();
		uint fading = 0;
		for ( int i = 0; i + 4 <= Math.Min( rest.Length, 44 ) && fading == 0; i++ )
		{
			uint id = U32( rest, i );
			if ( id != 0 && fadings.ContainsKey( id ) )
				fading = id;
		}

		return (new SoundNode
		{
			Id = U32( body, 0 ), Kind = kind, Parent = parent, Media = recording, Fading = fading,
			Volume = Value( 0 ) + Value( 33 ), Pitch = Value( 2 ), Muffled = Value( 3 ), Delay = Value( 59 ),
			VolumeRange = ranges.GetValueOrDefault( 0 ), PitchRange = ranges.GetValueOrDefault( 2 ),
			Endless = set.TryGetValue( 58, out int loop ) && U32( body, loop ) == 0,
		}, rest);
	}

	void ReadChildren( SoundNode node, byte[] rest )
	{
		if ( node.Kind == NodeKind.Sound )
			return;

		// The lists come after parts of various lengths, and are told by what's in them
		for ( int at = 0; at + 8 <= rest.Length; at++ )
		{
			uint count = U32( rest, at );
			if ( count is 0 or > 400 || at + 4 + 4 * count > rest.Length )
				continue;
			var ids = Enumerable.Range( 0, (int)count ).Select( x => U32( rest, at + 4 + 4 * x ) ).ToArray();
			if ( !ids.All( nodes.ContainsKey ) )
				continue;

			node.Children = ids;
			if ( node.Kind == NodeKind.Pick && at >= 24 )
			{
				node.Series = U16( rest, at - 24 ) == 0 && (rest[at - 1] & 8) != 0;
				node.StepTime = F32( rest, at - 18 ) / 1000;
				node.Step = (SeriesStep)rest[at - 4];
			}
			else if ( node.Kind == NodeKind.Switch && at >= 9 )
			{
				node.Group = U32( rest, at - 9 );
				node.Default = U32( rest, at - 5 );
				node.Cases = new();
				int list = at + 4 + 4 * ids.Length, cases = (int)U32( rest, list );
				list += 4;
				for ( int i = 0; i < cases && list + 8 <= rest.Length; i++ )
				{
					uint value = U32( rest, list );
					int those = (int)U32( rest, list + 4 );
					node.Cases[value] = Enumerable.Range( 0, those ).Select( x => U32( rest, list + 8 + 4 * x ) ).ToArray();
					list += 8 + 4 * those;
				}
			}
			return;
		}
	}

	static Cue ReadAction( byte[] body )
	{
		int type = U16( body, 4 ), at = 11, count = body[at];
		uint target = U32( body, 6 );
		var set = new Dictionary<int, int>();
		for ( int i = 0; i < count; i++ )
			set[body[at + 1 + i]] = at + 1 + count + 4 * i;
		at += 1 + 5 * count;
		at += 1 + 9 * body[at];

		float delay = set.TryGetValue( 14, out int where ) ? U32( body, where ) / 1000f : 0;
		float fade = set.TryGetValue( 15, out where ) ? U32( body, where ) / 1000f : 0;
		float chance = set.TryGetValue( 16, out where ) ? F32( body, where ) / 100 : 1;
		return type switch
		{
			0x403 => new Cue( CueKind.Play, target ) { Delay = delay, Fade = fade, Chance = chance },
			0x102 or 0x103 => new Cue( CueKind.Stop, target ) { Delay = delay, Fade = fade },
			0x1901 when at + 8 <= body.Length => new Cue( CueKind.Switch, U32( body, at ) ) { Value = U32( body, at + 4 ) },
			_ => null,
		};
	}

	static Fading ReadFading( byte[] body )
	{
		int at = 4;
		at += (body[at] & 1) != 0 ? 21 : 1;
		int which = (sbyte)body[at], curves = body[at + 7];
		at += 8;
		for ( int i = 0; i < curves; i++ )
		{
			int points = U16( body, at + 1 ), from = at + 3;
			at = from + 12 * points;
			if ( i != which || points < 2 )
				continue;

			float reach = F32( body, from + 12 * (points - 1) );
			var levels = new float[Fading.Steps + 1];
			for ( int step = 0; step <= Fading.Steps; step++ )
			{
				float far = reach * step / Fading.Steps;
				int next = 1;
				while ( next < points - 1 && F32( body, from + 12 * next ) < far )
					next++;
				int before = from + 12 * (next - 1), after = from + 12 * next;
				float wide = F32( body, after ) - F32( body, before ), along = wide > 0 ? Math.Clamp( (far - F32( body, before )) / wide, 0, 1 ) : 1;
				float a = F32( body, before + 4 ), b = F32( body, after + 4 );
				levels[step] = Math.Clamp( 1 + a + (b - a) * Bend( U32( body, before + 8 ), along ), 0, 1 );
			}
			return new Fading( MathF.Max( reach, 1 ), levels );
		}
		return new Fading( 30, Enumerable.Range( 0, Fading.Steps + 1 ).Select( x => 1 - x / (float)Fading.Steps ).ToArray() );
	}

	/// <summary>How the game goes from one point of a curve to the next.</summary>
	static float Bend( uint kind, float x ) => kind switch
	{
		0 => 1 - MathF.Pow( 1 - x, 3 ),
		1 => MathF.Sin( x * MathF.PI / 2 ),
		2 => 1 - MathF.Pow( 1 - x, 1.4f ),
		3 => x < 0.5f ? (1 - MathF.Pow( 1 - 2 * x, 2 )) / 2 : (1 + MathF.Pow( 2 * x - 1, 2 )) / 2,
		5 => x * x * (3 - 2 * x),
		6 => MathF.Pow( x, 1.4f ),
		7 => 1 - MathF.Cos( x * MathF.PI / 2 ),
		8 => x * x * x,
		9 => x < 1 ? 0 : 1,
		_ => x,
	};
}
