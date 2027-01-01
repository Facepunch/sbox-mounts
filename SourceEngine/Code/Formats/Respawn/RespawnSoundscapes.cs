using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Source1;

/// <summary>
/// Parses Respawn's soundscape script (<c>scripts/audio/audio_soundscapes.txt</c>) to map
/// <c>trigger_soundscape.play_event</c> block names to their <c>playlooping</c> Miles event names.
/// </summary>
internal static class RespawnSoundscapes
{
	private const string ScriptPath = "scripts/audio/audio_soundscapes.txt";

	private static readonly Regex BlockPattern = new( @"""(?<name>[^""]+)""\s*\{(?<body>.*?)\}",
		RegexOptions.Singleline | RegexOptions.Compiled );

	private static readonly Regex LoopPattern = new( @"""playlooping""\s*""(?<sound>[^""]*)""",
		RegexOptions.IgnoreCase | RegexOptions.Compiled );

	private static readonly ConditionalWeakTable<R2.Mount, IReadOnlyDictionary<string, string>> Cache = new();

	internal static IReadOnlyDictionary<string, string> Load( R2.Mount mount ) =>
		mount is null ? new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase ) : Cache.GetValue( mount, ReadFromMount );

	internal static Dictionary<string, string> Parse( string text )
	{
		var loops = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );
		if ( string.IsNullOrEmpty( text ) )
			return loops;

		foreach ( Match block in BlockPattern.Matches( text ) )
		{
			var loop = LoopPattern.Match( block.Groups["body"].Value );
			if ( !loop.Success )
				continue;

			var sound = loop.Groups["sound"].Value.Trim();
			if ( sound.Length == 0 )
				continue;

			loops[block.Groups["name"].Value.Trim()] = sound;
		}

		return loops;
	}

	private static IReadOnlyDictionary<string, string> ReadFromMount( R2.Mount mount )
	{
		if ( !mount.TryOpenContentFile( ScriptPath, out var stream ) )
			return new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );

		using var reader = new StreamReader( stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true );
		return Parse( reader.ReadToEnd() );
	}
}
