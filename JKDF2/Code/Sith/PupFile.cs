using System;
using System.Globalization;
using System.Text;

namespace SithEngine.Sith;

public readonly record struct PupSubmode(
	int Mode,
	string Submode,
	string KeyframeName,
	uint Flags,
	int LoPri,
	int HiPri )
{
	/// <summary>Flags 0x04 (hold at end) and 0x20 (stop at end) mark non-looping clips.</summary>
	public bool IsLooping => (Flags & 0x24) == 0;
}

public sealed class PupFile
{
	public List<PupSubmode> Submodes { get; } = [];
	public Dictionary<int, int> ModeParents { get; } = [];
	public Dictionary<int, int> Joints { get; } = [];

	/// <summary>Resolves a submode for the given major mode, walking ModeParents (basedon) up to Mode 0.</summary>
	public bool TryResolveSubmode( int mode, string submode, out PupSubmode resolved )
	{
		if ( !string.IsNullOrWhiteSpace( submode ) )
		{
			int current = mode;
			int guard = 0;
			while ( guard++ < 8 )
			{
				for ( int i = 0; i < Submodes.Count; i++ )
				{
					var s = Submodes[i];
					if ( s.Mode == current && s.Submode.Equals( submode, StringComparison.OrdinalIgnoreCase ) )
					{
						resolved = s;
						return true;
					}
				}

				if ( ModeParents.TryGetValue( current, out int parent ) && parent != current )
					current = parent;
				else if ( current != 0 )
					current = 0;
				else
					break;
			}
		}

		resolved = default;
		return false;
	}

	/// <summary>Gets all effective submodes across all declared modes (including inherited basedon fallbacks).</summary>
	public IEnumerable<PupSubmode> EnumerateDeclaredSubmodes() => Submodes;

	public static PupFile Parse( byte[] data, string sourceName = "" )
	{
		if ( data is null || data.Length == 0 )
			throw new InvalidDataException( $"Empty .PUP data{(string.IsNullOrEmpty( sourceName ) ? "" : $" in {sourceName}")}." );

		var pup = new PupFile();
		int currentMode = 0;
		bool inJoints = false;

		using var reader = new StreamReader( new MemoryStream( data, writable: false ), Encoding.ASCII );
		while ( reader.ReadLine() is { } raw )
		{
			int commentIdx = raw.IndexOf( '#' );
			var clean = (commentIdx >= 0 ? raw[..commentIdx] : raw).Trim();
			if ( clean.Length == 0 )
				continue;

			if ( clean.Equals( "joints", StringComparison.OrdinalIgnoreCase ) )
			{
				inJoints = true;
				continue;
			}

			if ( clean.StartsWith( "mode", StringComparison.OrdinalIgnoreCase ) &&
				clean.Contains( '=' ) )
			{
				inJoints = false;
				ParseModeHeader( clean, pup, ref currentMode );
				continue;
			}

			if ( inJoints )
			{
				int eq = clean.IndexOf( '=' );
				if ( eq > 0 &&
					int.TryParse( clean[..eq].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int jointType ) &&
					int.TryParse( clean[(eq + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int nodeIdx ) )
				{
					pup.Joints[jointType] = nodeIdx;
				}
				continue;
			}

			var tokens = clean.Split( (char[])null, StringSplitOptions.RemoveEmptyEntries );
			if ( tokens.Length < 2 )
				continue;

			var submode = tokens[0];
			var keyframe = tokens[1];
			if ( keyframe.Equals( "none", StringComparison.OrdinalIgnoreCase ) )
				continue;

			uint flags = tokens.Length >= 3 ? ParseHexOrUInt( tokens[2] ) : 0u;
			int loPri = tokens.Length >= 4 && int.TryParse( tokens[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int lo ) ? lo : 0;
			int hiPri = tokens.Length >= 5 && int.TryParse( tokens[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out int hi ) ? hi : 0;

			pup.Submodes.Add( new PupSubmode( currentMode, submode, keyframe, flags, loPri, hiPri ) );
		}

		return pup;
	}

	private static void ParseModeHeader( string line, PupFile pup, ref int currentMode )
	{
		var parts = line.Split( ',', StringSplitOptions.RemoveEmptyEntries );
		int? modeId = null;
		int? basedOn = null;

		foreach ( var part in parts )
		{
			int eq = part.IndexOf( '=' );
			if ( eq <= 0 )
				continue;

			var key = part[..eq].Trim();
			var val = part[(eq + 1)..].Trim();
			if ( key.Equals( "mode", StringComparison.OrdinalIgnoreCase ) &&
				int.TryParse( val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int m ) )
			{
				modeId = m;
			}
			else if ( key.Equals( "basedon", StringComparison.OrdinalIgnoreCase ) &&
				int.TryParse( val, NumberStyles.Integer, CultureInfo.InvariantCulture, out int b ) )
			{
				basedOn = b;
			}
		}

		if ( modeId is { } id )
		{
			currentMode = id;
			if ( basedOn is { } parent )
				pup.ModeParents[id] = parent;
		}
	}

	private static uint ParseHexOrUInt( string s )
	{
		if ( s.StartsWith( "0x", StringComparison.OrdinalIgnoreCase ) )
			return uint.TryParse( s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint h ) ? h : 0u;

		return uint.TryParse( s, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint u ) ? u : 0u;
	}
}
