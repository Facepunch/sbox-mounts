using System;
using System.Globalization;
using System.Text;

namespace SithEngine.Sith;

/// <summary>Single ordered instinct entry from a Sith Engine .AI file.</summary>
public sealed record AiInstinctEntry( string Name, float[] Args )
{
	public float GetArg( int index, float fallback = 0f ) =>
		(uint)index < (uint)Args.Length ? Args[index] : fallback;

	public int GetIntArg( int index, int fallback = 0 ) =>
		(uint)index < (uint)Args.Length ? (int)Args[index] : fallback;
}

/// <summary>Clean-room parser for Sith Engine ASCII .AI behavior tables (matching OpenJKDF2 sithAIClass.c).</summary>
public sealed class AiFile
{
	public string SourceName { get; private set; } = string.Empty;
	public float Alignment { get; private set; } = 0f;
	public float Rank { get; private set; } = 0f;
	public float Fov { get; private set; } = 180f;
	public float MaxStep { get; private set; } = 0.5f;
	public float SightDist { get; private set; } = 20f;
	public float HearDist { get; private set; } = 10f;
	public float WakeupDist { get; private set; } = 0f;
	public float Accuracy { get; private set; } = 0.5f;

	/// <summary>Cosine of half the horizontal FOV angle (matching OpenJKDF2 pClass->fov).</summary>
	public float FovCos => MathF.Cos( Math.Clamp( Fov, 0f, 360f ) * 0.5f * (MathF.PI / 180f) );

	/// <summary>Ordered list of all instincts in this .AI file, preserving duplicate instincts.</summary>
	public List<AiInstinctEntry> Entries { get; } = [];

	/// <summary>First-seen lookup dictionary preserved for legacy callers.</summary>
	public Dictionary<string, float[]> Instincts { get; } = new( StringComparer.OrdinalIgnoreCase );

	public bool HasInstinct( string name ) => Instincts.ContainsKey( name );
	public bool TryGetInstinct( string name, out float[] args ) => Instincts.TryGetValue( name, out args );

	public IEnumerable<AiInstinctEntry> GetInstincts( string name )
	{
		foreach ( var entry in Entries )
		{
			if ( entry.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) )
				yield return entry;
		}
	}

	public bool IsSaberFighter => HasInstinct( "SaberFighting" );
	public bool IsRangedShooter => HasInstinct( "PrimaryFire" ) || HasInstinct( "LobFire" ) || HasInstinct( "TurretFire" );
	public bool CanCircleStrafe => HasInstinct( "CircleStrafe" );
	public bool CanRetreat => HasInstinct( "Retreat" );
	public bool CanJump => HasInstinct( "Jump" );
	public bool HasForcePowers => HasInstinct( "ForcePowers" );
	public bool IsHitAndRun => HasInstinct( "HitAndRun" ) || HasInstinct( "Withdraw" );

	public static AiFile Parse( byte[] data, string name = null )
	{
		ArgumentNullException.ThrowIfNull( data );

		var file = new AiFile { SourceName = name ?? string.Empty };
		using var reader = new StreamReader( new MemoryStream( data, writable: false ), Encoding.ASCII );

		while ( reader.ReadLine() is { } raw )
		{
			int commentIdx = raw.IndexOf( '#' );
			var line = (commentIdx >= 0 ? raw[..commentIdx] : raw).Trim();
			if ( line.Length == 0 )
				continue;

			if ( line.Contains( '=' ) && IsHeaderLine( line ) )
			{
				foreach ( var part in line.Split( [',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries ) )
				{
					int eq = part.IndexOf( '=' );
					if ( eq <= 0 )
						continue;

					var k = part[..eq].Trim();
					var v = ParseFloat( part[(eq + 1)..] );
					if ( k.Equals( "alignment", StringComparison.OrdinalIgnoreCase ) ) file.Alignment = v;
					else if ( k.Equals( "rank", StringComparison.OrdinalIgnoreCase ) ) file.Rank = v;
					else if ( k.Equals( "fov", StringComparison.OrdinalIgnoreCase ) ) file.Fov = v;
					else if ( k.Equals( "maxstep", StringComparison.OrdinalIgnoreCase ) ) file.MaxStep = v;
					else if ( k.Equals( "sightdist", StringComparison.OrdinalIgnoreCase ) ) file.SightDist = v;
					else if ( k.Equals( "heardist", StringComparison.OrdinalIgnoreCase ) ) file.HearDist = v;
					else if ( k.Equals( "wakeupdist", StringComparison.OrdinalIgnoreCase ) ) file.WakeupDist = v;
					else if ( k.Equals( "accuracy", StringComparison.OrdinalIgnoreCase ) ) file.Accuracy = v;
				}
				continue;
			}

			var tokens = line.Split( [' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries );
			if ( tokens.Length == 0 )
				continue;

			string instinctName = tokens[0];
			var args = tokens.Length > 1 ? new float[tokens.Length - 1] : [];
			for ( int i = 1; i < tokens.Length; i++ )
				args[i - 1] = ParseFloat( tokens[i] );

			file.Entries.Add( new AiInstinctEntry( instinctName, args ) );
			file.Instincts.TryAdd( instinctName, args );
		}

		return file;
	}

	private static bool IsHeaderLine( string line )
	{
		return line.Contains( "alignment", StringComparison.OrdinalIgnoreCase )
			|| line.Contains( "sightdist", StringComparison.OrdinalIgnoreCase )
			|| line.Contains( "heardist", StringComparison.OrdinalIgnoreCase )
			|| line.Contains( "accuracy", StringComparison.OrdinalIgnoreCase )
			|| line.Contains( "fov", StringComparison.OrdinalIgnoreCase )
			|| line.Contains( "maxstep", StringComparison.OrdinalIgnoreCase );
	}

	private static float ParseFloat( string s )
	{
		return float.TryParse( s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float val ) ? val : 0f;
	}
}
