using System;
using System.Text;

namespace Source1;

/// <summary>
/// Reads the text form of a Source 1 DMX file (<c>keyvalues2</c> encoding) into the same <see cref="VmtNode"/> tree as KeyValues.
/// Attributes are written <c>"name" "type" "value"</c>, elements <c>"name" "type" { … }</c> and arrays <c>"name" "type" [ … ]</c>.
/// The type token is dropped; an array becomes a block whose children are named by their element type or index.
/// </summary>
internal static class KeyValues2
{
	/// <summary>The document's root element, or null when it has none. Throws <see cref="InvalidDataException"/> on malformed text.</summary>
	internal static VmtNode ParseRoot( string text, string path )
	{
		var reader = new Reader( text, path );
		if ( reader.Next() is not { } name ) return null;
		if ( name.IsPunctuation ) throw reader.Error( "expected the root element's name" );
		reader.Expect( '{' );
		return new VmtNode( name.Text, null, reader.ReadBody() );
	}

	readonly record struct Token( string Text, bool IsPunctuation );

	sealed class Reader( string text, string path )
	{
		int _position;
		int _line = 1;
		Token? _peeked;

		internal InvalidDataException Error( string message ) => new( $"{path}:{_line}: {message}" );

		internal Token? Peek() => _peeked ??= Read();

		internal Token? Next()
		{
			var token = Peek();
			_peeked = null;
			return token;
		}

		internal void Expect( char punctuation )
		{
			if ( Next() is not { IsPunctuation: true } token || token.Text[0] != punctuation )
				throw Error( $"expected '{punctuation}'" );
		}

		/// <summary>Children up to the closing brace, which this consumes.</summary>
		internal List<VmtNode> ReadBody()
		{
			var children = new List<VmtNode>();
			while ( true )
			{
				if ( Next() is not { } key ) throw Error( "unexpected end of file inside an element" );
				if ( key is { IsPunctuation: true } )
				{
					if ( key.Text == "}" ) return children;
					throw Error( $"unexpected '{key.Text}'" );
				}
				if ( Next() is not { IsPunctuation: false } type ) throw Error( $"'{key.Text}' has no type" );
				children.Add( ReadValue( key.Text, type.Text ) );
			}
		}

		VmtNode ReadValue( string name, string type )
		{
			if ( Next() is not { } value ) throw Error( $"'{name}' has no value" );
			if ( !value.IsPunctuation ) return new VmtNode( name, value.Text, null );
			return value.Text switch
			{
				"{" => new VmtNode( name, null, ReadBody() ),
				"[" => new VmtNode( name, null, ReadArray() ),
				_ => throw Error( $"unexpected '{value.Text}' after '{name}'" )
			};
		}

		List<VmtNode> ReadArray()
		{
			var items = new List<VmtNode>();
			while ( true )
			{
				if ( Next() is not { } item ) throw Error( "unexpected end of file inside an array" );
				if ( item.IsPunctuation )
				{
					if ( item.Text == "]" ) return items;
					if ( item.Text == "," ) continue;
					throw Error( $"unexpected '{item.Text}' in an array" );
				}
				// An element is "type" { … }; anything else is a bare value.
				if ( Peek() is { IsPunctuation: true } open && open.Text == "{" )
				{
					Next();
					items.Add( new VmtNode( item.Text, null, ReadBody() ) );
				}
				else items.Add( new VmtNode( items.Count.ToString(), item.Text, null ) );
			}
		}

		Token? Read()
		{
			while ( _position < text.Length )
			{
				var c = text[_position];
				if ( c == '\n' ) _line++;
				if ( char.IsWhiteSpace( c ) ) { _position++; continue; }
				if ( c == '/' && Matches( "//" ) ) { SkipTo( '\n' ); continue; }
				if ( c == '<' && Matches( "<!--" ) )
				{
					var end = text.IndexOf( "-->", _position, StringComparison.Ordinal );
					if ( end < 0 ) throw Error( "unterminated comment" );
					_line += CountLines( _position, end );
					_position = end + 3;
					continue;
				}
				if ( c is '{' or '}' or '[' or ']' or ',' )
				{
					_position++;
					return new Token( c.ToString(), true );
				}
				if ( c == '"' ) return new Token( ReadQuoted(), false );
				throw Error( $"unexpected character '{c}'" );
			}
			return null;
		}

		string ReadQuoted()
		{
			var builder = new StringBuilder();
			_position++;
			while ( _position < text.Length )
			{
				var c = text[_position++];
				if ( c == '"' ) return builder.ToString();
				if ( c == '\n' ) _line++;
				// Backslashes are literal in keyvalues2 text, as in Source's own reader.
				builder.Append( c );
			}
			throw Error( "unterminated string" );
		}

		bool Matches( string literal ) => string.CompareOrdinal( text, _position, literal, 0, literal.Length ) == 0;

		void SkipTo( char terminator )
		{
			var end = text.IndexOf( terminator, _position );
			_position = end < 0 ? text.Length : end;
		}

		int CountLines( int from, int to )
		{
			var lines = 0;
			for ( var i = from; i < to; i++ )
				if ( text[i] == '\n' ) lines++;
			return lines;
		}
	}
}
