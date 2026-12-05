using Sandbox;
using System;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Npcs;

partial class PawnCatalog
{
	readonly record struct VoiceLines( string[] Pain, string[] Screams );

	VoiceLines Voice( string dialog, BaseFileSystem files, GameMount mount, Dictionary<string, VoiceLines> cache )
	{
		if ( cache.TryGetValue( dialog, out var result ) ) return result;
		if ( !entries.TryGetValue( dialog, out var entry ) || dialog == "Postal2Game/P2Dialog" ) return new( [], [] );
		var inherited = Voice( entry.Parent, files, mount, cache );
		using var stream = files.OpenRead( entry.File );
		var source = entry.Package.ClassText( stream, entry.Export );
		List<string> pain = null, screams = null;
		// FillInLines declares the sound lists with Clear and AddTo calls instead of class defaults.
		var text = source.AsSpan();
		while ( !text.IsEmpty )
		{
			var word = NextToken( ref text );
			bool clear = word.Equals( "Clear", StringComparison.OrdinalIgnoreCase );
			if ( !clear && !word.Equals( "AddTo", StringComparison.OrdinalIgnoreCase ) ) continue;
			if ( !NextToken( ref text ).SequenceEqual( "(" ) ) continue;
			var list = NextToken( ref text );
			bool scream = list.Equals( "lScreaming", StringComparison.OrdinalIgnoreCase );
			if ( !scream && !list.Equals( "lGotHit", StringComparison.OrdinalIgnoreCase ) ) continue;
			ref var sounds = ref (scream ? ref screams : ref pain);
			if ( clear ) { sounds = []; continue; }
			if ( !NextToken( ref text ).SequenceEqual( "," ) ) continue;
			var literal = NextToken( ref text );
			if ( literal.Length <= 2 || literal[0] != '"' || literal[^1] != '"' ) continue;
			var path = mount.AssetUri( entry.Package, "sounds", literal[1..^1].ToString().Replace( '.', '/' ), "vsnd" );
			if ( mount.GetByPath( path ) is not null ) (sounds ??= [.. (scream ? inherited.Screams : inherited.Pain)]).Add( path );
		}
		return cache[dialog] = new( pain?.ToArray() ?? inherited.Pain, screams?.ToArray() ?? inherited.Screams );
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
