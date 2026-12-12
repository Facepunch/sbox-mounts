using System;
using System.Globalization;
using System.Text;

namespace SithEngine.Sith;

public readonly record struct KeyMarker( float Frame, int Type );

public readonly record struct KeyEntry(
	int Frame,
	uint Flags,
	Vector3 Position,
	Vector3 Rotation,
	Vector3 DeltaPosition,
	Vector3 DeltaRotation );

public sealed class KeyNode
{
	public int NodeIndex { get; init; }
	public string MeshName { get; init; } = string.Empty;
	public KeyEntry[] Entries { get; init; } = [];
}

public sealed class KeyFile
{
	public uint Flags { get; private set; }
	public uint Type { get; private set; }
	public int FrameCount { get; private set; }
	public float Fps { get; private set; } = 15f;
	public int JointCount { get; private set; }
	public KeyMarker[] Markers { get; private set; } = [];
	public KeyNode[] Nodes { get; private set; } = [];

	public static KeyFile Parse( byte[] data, string sourceName = "" )
	{
		if ( data is null || data.Length == 0 )
			throw new InvalidDataException( $"Empty .KEY data{(string.IsNullOrEmpty( sourceName ) ? "" : $" in {sourceName}")}." );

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

		var key = new KeyFile();
		var nodeList = new List<KeyNode>();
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
					key.ParseHeader( lines, ref cursor );
					break;

				case "MARKERS":
					key.ParseMarkers( lines, ref cursor );
					break;

				case "KEYFRAME NODES":
					ParseNodes( lines, ref cursor, nodeList );
					break;
			}
		}

		int maxNodeIdx = -1;
		foreach ( var n in nodeList )
		{
			if ( n.NodeIndex > maxNodeIdx )
				maxNodeIdx = n.NodeIndex;
		}

		int arrayLen = Math.Max( key.JointCount, maxNodeIdx + 1 );
		key.Nodes = new KeyNode[arrayLen];
		foreach ( var n in nodeList )
		{
			if ( (uint)n.NodeIndex < (uint)arrayLen )
				key.Nodes[n.NodeIndex] = n;
		}

		key.FrameCount = Math.Max( 1, key.FrameCount );
		if ( key.Fps <= 0f )
			key.Fps = 15f;

		return key;
	}

	public (Vector3 Position, Vector3 Rotation) EvaluateNode( int nodeIndex, float frame, Vector3 bindPos, Vector3 bindRot )
	{
		if ( (uint)nodeIndex >= (uint)Nodes.Length || Nodes[nodeIndex] is not { Entries.Length: > 0 } node )
			return (bindPos, bindRot);

		var entries = node.Entries;
		var active = entries[0];
		for ( int i = 1; i < entries.Length; i++ )
		{
			if ( entries[i].Frame <= frame )
				active = entries[i];
			else
				break;
		}

		float dt = MathF.Max( 0f, frame - active.Frame );
		var pos = (active.Flags & 0x01) != 0 ? active.Position + active.DeltaPosition * dt : active.Position;
		var rot = (active.Flags & 0x02) != 0 ? active.Rotation + active.DeltaRotation * dt : active.Rotation;
		return (pos, rot);
	}

	private void ParseHeader( List<string> lines, ref int cursor )
	{
		while ( cursor < lines.Count && !IsSection( lines[cursor] ) )
		{
			var t = SplitTokens( lines[cursor++] );
			if ( t.Length < 2 )
				continue;

			switch ( t[0].ToUpperInvariant() )
			{
				case "FLAGS":
					Flags = ParseHexOrUInt( t[1] );
					break;
				case "TYPE":
					Type = ParseHexOrUInt( t[1] );
					break;
				case "FRAMES":
					FrameCount = ParseInt( t[1] );
					break;
				case "FPS":
					Fps = ParseFloat( t[1] );
					break;
				case "JOINTS":
					JointCount = ParseInt( t[1] );
					break;
			}
		}
	}

	private void ParseMarkers( List<string> lines, ref int cursor )
	{
		if ( cursor >= lines.Count || IsSection( lines[cursor] ) )
			return;

		var hdr = SplitTokens( lines[cursor] );
		if ( hdr.Length < 2 || !hdr[0].Equals( "MARKERS", StringComparison.OrdinalIgnoreCase ) )
			return;

		int count = Math.Max( 0, ParseInt( hdr[1] ) );
		cursor++;

		var list = new List<KeyMarker>( count );
		for ( int i = 0; i < count && cursor < lines.Count && !IsSection( lines[cursor] ); i++ )
		{
			var row = SplitTokens( lines[cursor++] );
			if ( row.Length >= 2 )
				list.Add( new KeyMarker( ParseFloat( row[0] ), ParseInt( row[1] ) ) );
		}

		Markers = [.. list];
	}

	private static void ParseNodes( List<string> lines, ref int cursor, List<KeyNode> nodeList )
	{
		while ( cursor < lines.Count && !IsSection( lines[cursor] ) )
		{
			var t = SplitTokens( lines[cursor] );
			if ( t.Length >= 2 && t[0].Equals( "NODES", StringComparison.OrdinalIgnoreCase ) )
			{
				cursor++;
				continue;
			}

			if ( t.Length >= 2 && t[0].Equals( "NODE", StringComparison.OrdinalIgnoreCase ) )
			{
				int nodeIdx = ParseInt( t[1] );
				cursor++;

				string meshName = string.Empty;
				int entryCount = 0;

				while ( cursor < lines.Count && !IsSection( lines[cursor] ) )
				{
					var line = lines[cursor];
					var nt = SplitTokens( line );
					if ( nt.Length >= 2 && nt[0].Equals( "NODE", StringComparison.OrdinalIgnoreCase ) )
						break;

					if ( line.StartsWith( "MESH NAME", StringComparison.OrdinalIgnoreCase ) )
					{
						meshName = line["MESH NAME".Length..].Trim();
						cursor++;
						continue;
					}

					if ( nt.Length >= 2 && nt[0].Equals( "ENTRIES", StringComparison.OrdinalIgnoreCase ) )
					{
						entryCount = Math.Max( 0, ParseInt( nt[1] ) );
						cursor++;
						break;
					}

					cursor++;
				}

				var entries = new List<KeyEntry>( entryCount );
				for ( int e = 0; e < entryCount && cursor < lines.Count && !IsSection( lines[cursor] ); e++ )
				{
					var row1 = SplitTokens( lines[cursor] );
					if ( row1.Length >= 2 && row1[0].Equals( "NODE", StringComparison.OrdinalIgnoreCase ) )
						break;

					cursor++;
					if ( row1.Length < 9 )
						continue;

					int frame = ParseInt( row1[1] );
					uint flags = ParseHexOrUInt( row1[2] );
					var pos = new Vector3( ParseFloat( row1[3] ), ParseFloat( row1[4] ), ParseFloat( row1[5] ) );
					var rot = new Vector3( ParseFloat( row1[6] ), ParseFloat( row1[7] ), ParseFloat( row1[8] ) );

					Vector3 dPos = Vector3.Zero;
					Vector3 dRot = Vector3.Zero;

					if ( row1.Length >= 15 )
					{
						dPos = new Vector3( ParseFloat( row1[9] ), ParseFloat( row1[10] ), ParseFloat( row1[11] ) );
						dRot = new Vector3( ParseFloat( row1[12] ), ParseFloat( row1[13] ), ParseFloat( row1[14] ) );
					}
					else if ( cursor < lines.Count && !IsSection( lines[cursor] ) )
					{
						var nextToks = SplitTokens( lines[cursor] );
						if ( nextToks.Length >= 6 && !nextToks[0].EndsWith( ':' ) && !nextToks[0].Equals( "NODE", StringComparison.OrdinalIgnoreCase ) )
						{
							cursor++;
							dPos = new Vector3( ParseFloat( nextToks[0] ), ParseFloat( nextToks[1] ), ParseFloat( nextToks[2] ) );
							dRot = new Vector3( ParseFloat( nextToks[3] ), ParseFloat( nextToks[4] ), ParseFloat( nextToks[5] ) );
						}
					}

					entries.Add( new KeyEntry( frame, flags, pos, rot, dPos, dRot ) );
				}

				nodeList.Add( new KeyNode
				{
					NodeIndex = nodeIdx,
					MeshName = meshName,
					Entries = [.. entries]
				} );
				continue;
			}

			cursor++;
		}
	}

	private static bool IsSection( string line ) => line.StartsWith( "SECTION:", StringComparison.OrdinalIgnoreCase );

	private static string[] SplitTokens( string line ) => line.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );

	private static int ParseInt( string s ) => int.TryParse( s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v ) ? v : 0;

	private static uint ParseHexOrUInt( string s )
	{
		if ( s.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) )
			return uint.TryParse( s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint h ) ? h : 0u;

		return uint.TryParse( s, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint u ) ? u : 0u;
	}

	private static float ParseFloat( string s ) => float.TryParse( s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v ) ? v : 0f;
}
