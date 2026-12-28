using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Prey.Formats;

/// <summary>An element of one of the game's XML files. Most are stored in a binary form, and those of the levels as text.</summary>
internal sealed class CryXml
{
	public string Tag { get; private init; }
	public Dictionary<string, string> Attributes { get; } = new( StringComparer.OrdinalIgnoreCase );
	public List<CryXml> Children { get; } = new();

	public string this[string name] => Attributes.GetValueOrDefault( name );

	public CryXml Child( string tag )
	{
		foreach ( var child in Children )
		{
			if ( child.Tag.Equals( tag, StringComparison.OrdinalIgnoreCase ) )
				return child;
		}
		return null;
	}

	/// <summary>A number, with a fallback for when it's missing.</summary>
	public float Number( string name, float fallback ) => float.TryParse( this[name], NumberStyles.Float, CultureInfo.InvariantCulture, out float value ) ? value : fallback;

	/// <summary>Numbers between commas, such as a colour. Missing ones are zero.</summary>
	public float[] Numbers( string name, int count )
	{
		var result = new float[count];
		var parts = (this[name] ?? "").Split( ',' );
		for ( int i = 0; i < count && i < parts.Length; i++ )
			float.TryParse( parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out result[i] );
		return result;
	}

	public static CryXml Read( byte[] data )
	{
		if ( data is null || data.Length < 8 )
			throw new InvalidDataException( "Not an XML file" );
		if ( !data.AsSpan( 0, 8 ).SequenceEqual( "CryXmlB\0"u8 ) )
			return ReadText( Encoding.UTF8.GetString( data ) );

		int I32( int at ) => BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( at ) );
		int nodes = I32( 12 ), count = I32( 16 ), attributes = I32( 20 ), children = I32( 28 ), strings = I32( 36 );
		string Text( int offset )
		{
			var rest = data.AsSpan( strings + offset );
			return Encoding.UTF8.GetString( rest.Slice( 0, rest.IndexOf( (byte)0 ) ) );
		}

		var all = new CryXml[count];
		for ( int i = 0; i < count; i++ )
		{
			int at = nodes + i * 28;
			all[i] = new CryXml { Tag = Text( I32( at ) ) };
			int first = I32( at + 16 );
			for ( int a = 0; a < BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( at + 8 ) ); a++ )
				all[i].Attributes[Text( I32( attributes + (first + a) * 8 ) )] = Text( I32( attributes + (first + a) * 8 + 4 ) );
		}

		for ( int i = 0; i < count; i++ )
		{
			int at = nodes + i * 28;
			int first = I32( at + 20 );
			for ( int c = 0; c < BinaryPrimitives.ReadUInt16LittleEndian( data.AsSpan( at + 10 ) ); c++ )
				all[i].Children.Add( all[I32( children + (first + c) * 4 )] );
		}
		return all[0];
	}

	/// <summary>Only what these files have: elements with attributes. The text between those isn't kept.</summary>
	static CryXml ReadText( string text )
	{
		CryXml root = null;
		var open = new Stack<CryXml>();
		// The same few names come back thousands of times
		var names = new Dictionary<int, string>();
		string Name( int from, int to )
		{
			var span = text.AsSpan( from, to - from );
			int hash = string.GetHashCode( span );
			if ( names.TryGetValue( hash, out var known ) && span.SequenceEqual( known ) )
				return known;
			return names[hash] = span.ToString();
		}
		static bool Ends( char c ) => c is '>' or '/' or '=' || char.IsWhiteSpace( c );

		int at = 0;
		while ( (at = text.IndexOf( '<', at )) >= 0 )
		{
			at++;
			if ( at >= text.Length )
				break;
			if ( text[at] is '!' or '?' )
			{
				bool remark = string.CompareOrdinal( text, at, "!--", 0, 3 ) == 0;
				int end = text.IndexOf( remark ? "-->" : ">", at, StringComparison.Ordinal );
				if ( end < 0 )
					break;
				at = end + 1;
				continue;
			}
			if ( text[at] == '/' )
			{
				if ( open.Count > 0 )
					open.Pop();
				continue;
			}

			int from = at;
			while ( at < text.Length && !Ends( text[at] ) )
				at++;
			var element = new CryXml { Tag = Name( from, at ) };
			if ( open.Count > 0 )
				open.Peek().Children.Add( element );
			root ??= element;

			bool closed = false;
			while ( at < text.Length && text[at] != '>' )
			{
				if ( text[at] == '/' )
				{
					closed = true;
					at++;
					continue;
				}
				if ( char.IsWhiteSpace( text[at] ) )
				{
					at++;
					continue;
				}
				from = at;
				while ( at < text.Length && !Ends( text[at] ) )
					at++;
				var name = Name( from, at );
				while ( at < text.Length && text[at] is not ('"' or '\'' or '>') )
					at++;
				if ( at >= text.Length || text[at] == '>' )
					break;
				char quote = text[at++];
				int until = text.IndexOf( quote, at );
				if ( until < 0 )
					throw new InvalidDataException( "An XML file that breaks off" );
				element.Attributes[name] = Plain( text.Substring( at, until - at ) );
				at = until + 1;
				closed = false;
			}
			if ( !closed )
				open.Push( element );
		}
		return root ?? throw new InvalidDataException( "Not an XML file" );
	}

	static string Plain( string value ) => !value.Contains( '&' ) ? value
		: value.Replace( "&lt;", "<" ).Replace( "&gt;", ">" ).Replace( "&quot;", "\"" ).Replace( "&apos;", "'" ).Replace( "&amp;", "&" );
}
