using System.Text;
using System.Text.RegularExpressions;

namespace Diesel;

/// <summary>
/// Recovers event names from missions, world sounds, sequences and compiled Lua.
/// Banks contain only FNV-1 hashes; callers hash-match candidates, retaining ID access for unnamed events.
/// </summary>
static class SoundNames
{
	static readonly Regex Identifier = new( "[a-z][a-z0-9_]{2,63}" );

	public static Dictionary<uint, string> Collect( BundleDatabase database, IEnumerable<string> levelDirectories )
	{
		var names = new HashSet<string>( StringComparer.Ordinal );
		void Add( string name ) { if ( !string.IsNullOrWhiteSpace( name ) ) names.Add( name.Trim().ToLowerInvariant() ); }
		// CopSound builds these dynamically, so the full names aren't Lua literals.
		foreach ( var prefix in new[] { "po1", "po2", "po3", "po4", "sw1", "sw2", "sw3", "sw4",
			"th1", "th2", "th3", "bdz", "tsr", "clk", "cm1", "cm2", "cf1", "cf2", "cf3", "cf4", "cf5" } )
			foreach ( var suffix in new[] { "_c01x_plu", "_x01a_any_3p", "_x02a_any_3p", "_a01x_any", "_a02x_any", "_a03x_any" } )
				Add( prefix + suffix );

		foreach ( var level in levelDirectories )
		{
			try
			{
				foreach ( var element in MissionData.Read( database, level ).Elements.Values )
					if ( element.Class == "ElementPlaySound" ) Add( element.Text( "sound_event" ) );
			}
			catch ( InvalidDataException ) { }
			if ( database.Find( "world_sounds", $"{level}/world_sounds" ) is { } worldSounds )
			{
				try { Walk( ScriptData.Read( worldSounds ), t => { foreach ( var value in t.Values.OfType<string>() ) Add( value ); } ); }
				catch ( InvalidDataException ) { }
			}
		}

		ulong sequenceType = IdString.Hash( "sequence_manager" ), luaType = IdString.Hash( "lua" );
		foreach ( var entry in database.Entries.Values )
		{
			if ( entry.Type == sequenceType )
			{
				try
				{
					Walk( ScriptData.Read( database.Read( entry ) ), t =>
					{
						if ( t.Meta == "sound" && SequenceVisibility.Literal( t.Text( "event" ) ) is { } name ) Add( name );
					} );
				}
				catch ( InvalidDataException ) { }
			}
			else if ( entry.Type == luaType )
			{
				foreach ( Match match in Identifier.Matches( Encoding.Latin1.GetString( database.Read( entry ) ) ) ) Add( match.Value );
			}
		}

		var result = new Dictionary<uint, string>();
		foreach ( var name in names ) result.TryAdd( WwiseBank.Hash( name ), name );
		return result;
	}

	static void Walk( ScriptTable table, Action<ScriptTable> visit, HashSet<ScriptTable> seen = null )
	{
		seen ??= [];
		if ( !seen.Add( table ) ) return;
		visit( table );
		foreach ( var child in table.Children ) Walk( child, visit, seen );
	}

	/// <summary>Short bank name: <c>soundbanks/lvl_1wb_sfx</c> → <c>lvl_1wb_sfx</c>.</summary>
	public static string BankShortName( string bankPath ) => bankPath[(bankPath.LastIndexOf( '/' ) + 1)..];
}
