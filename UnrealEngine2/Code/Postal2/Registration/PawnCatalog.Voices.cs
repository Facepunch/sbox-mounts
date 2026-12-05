using Sandbox;
using System;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Npcs;

partial class PawnCatalog
{
	record struct VoiceLines( string[] Pain, string[] Screams, MountedPawn.VoiceLine[] Surprise, MountedPawn.VoiceLine[] Photo );
	static readonly string[] VoiceGroups = ["lGotHit", "lScreaming", "lWhatThe", "lChampPhotoReaction"];

	VoiceLines Voice( string dialog, BaseFileSystem files, GameMount mount, Dictionary<string, VoiceLines> cache )
	{
		if ( cache.TryGetValue( dialog, out var result ) ) return result;
		if ( !entries.TryGetValue( dialog, out var entry ) || dialog == "Postal2Game/P2Dialog" ) return new( [], [], [], [] );
		var inherited = Voice( entry.Parent, files, mount, cache );
		using var stream = files.OpenRead( entry.File );
		var source = entry.Package.ClassText( stream, entry.Export );
		var groups = new List<string>[VoiceGroups.Length];
		// FillInLines declares the sound lists with Clear and AddTo calls instead of class defaults.
		var text = source.AsSpan();
		while ( !text.IsEmpty )
		{
			var word = NextToken( ref text );
			bool clear = word.Equals( "Clear", StringComparison.OrdinalIgnoreCase );
			if ( !clear && !word.Equals( "AddTo", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !NextToken( ref text ).SequenceEqual( "(" ) ) continue;
			var list = NextToken( ref text );
			int group = 0;
			while ( group < VoiceGroups.Length && !list.Equals( VoiceGroups[group], StringComparison.OrdinalIgnoreCase ) ) group++;
			if ( group == VoiceGroups.Length ) continue;
			ref var sounds = ref groups[group];
			if ( clear ) { sounds = []; continue; }
			if ( !NextToken( ref text ).SequenceEqual( "," ) ) continue;
			var literal = NextToken( ref text );
			if ( literal.Length <= 2 || literal[0] != '"' || literal[^1] != '"' ) continue;
			var path = mount.AssetUri( entry.Package, "sounds", literal[1..^1].ToString().Replace( '.', '/' ), "vsnd" );
			if ( mount.GetByPath( path ) is not null )
			{
				if ( sounds is null )
					sounds = group switch
					{
						0 => [.. inherited.Pain],
						1 => [.. inherited.Screams],
						_ => new( Array.ConvertAll( group == 2 ? inherited.Surprise : inherited.Photo, item => item.Path ) )
					};
				sounds.Add( path );
			}
		}
		return cache[dialog] = new( groups[0]?.ToArray() ?? inherited.Pain, groups[1]?.ToArray() ?? inherited.Screams,
			TimedLines( groups[2] ) ?? inherited.Surprise, TimedLines( groups[3] ) ?? inherited.Photo );

		MountedPawn.VoiceLine[] TimedLines( List<string> paths ) =>
			paths?.ConvertAll( path => new MountedPawn.VoiceLine( path, mount.ReadSoundDuration( path ) ) ).ToArray();
	}

	static ReadOnlySpan<char> NextToken( ref ReadOnlySpan<char> text )
	{
		while ( !(text = text.TrimStart()).IsEmpty )
		{
			if ( text.StartsWith( "//" ) )
			{
				int end = text.IndexOfAny( '\r', '\n' );
				text = end < 0 ? default : text[end..];
				continue;
			}
			if ( text.StartsWith( "/*" ) )
			{
				int end = text[2..].IndexOf( "*/" );
				text = end < 0 ? default : text[(end + 4)..];
				continue;
			}

			int length = 1;
			if ( text[0] is '"' or '\'' )
			{
				while ( length < text.Length )
				{
					char ch = text[length++];
					if ( ch == text[0] ) break;
					if ( ch == '\\' && length < text.Length ) length++;
				}
			}
			else if ( char.IsLetterOrDigit( text[0] ) || text[0] == '_' )
				while ( length < text.Length && (char.IsLetterOrDigit( text[length] ) || text[length] == '_') ) length++;
			var token = text[..length];
			text = text[length..];
			return token;
		}
		return default;
	}
}
