using System;
using System.Buffers.Binary;
using System.Text;

namespace CrueltySquad.Godot;

/// <summary>
/// A compiled Godot 3 script (.gdc, bytecode 13), read for the lists of text it declares: the game keeps its civilians'
/// small talk (Scripts/Dialogue.gd) and its order of levels (Game_Manager.gd) in scripts rather than scenes. Nothing runs.
/// </summary>
public sealed class GdScriptFile
{
	const uint Magic = 0x43534447; // "GDSC"
	const int Version = 13;

	// GDScriptTokenizer's token numbers in Godot 3.5.
	const int Identifier = 1, Constant = 2, Assign = 23, ListOpen = 76, ListClose = 77, NewLine = 89, EndOfFile = 96;

	readonly List<string> _identifiers = [];
	readonly List<object> _constants = [];
	readonly List<(int Kind, int Value)> _tokens = [];

	public GdScriptFile( byte[] data )
	{
		int Int( int at ) => BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( at ) );

		if ( data.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian( data ) != Magic || Int( 4 ) != Version )
			throw new InvalidDataException( "Not a Godot 3.5 compiled script" );

		var (identifiers, constants, lines, tokens) = (Int( 8 ), Int( 12 ), Int( 16 ), Int( 20 ));
		var at = 24;

		for ( var i = 0; i < identifiers; i++ )
		{
			var length = Int( at );
			var name = data.AsSpan( at + 4, length ).ToArray();
			for ( var b = 0; b < length; b++ )
				name[b] ^= 0xb6;
			_identifiers.Add( Encoding.UTF8.GetString( name ).TrimEnd( '\0' ) );
			at += 4 + length;
		}

		for ( var i = 0; i < constants; i++ )
			_constants.Add( ReadConstant( data, ref at ) );

		at += lines * 8;

		for ( var i = 0; i < tokens; i++ )
		{
			// A byte, or four when the top bit of the first is set, with a number above the kind.
			var token = (int)data[at];
			if ( (token & 0x80) != 0 )
			{
				token = Int( at ) & ~0x80;
				at += 4;
			}
			else
			{
				at++;
			}
			if ( (token & 0xFF) == EndOfFile )
				break;
			_tokens.Add( (token & 0xFF, token >> 8) );
		}
	}

	/// <summary>
	/// The list <paramref name="name"/> is declared with: strings, and lists of them (<c>List&lt;object&gt;</c>). Null
	/// if the script has no such list.
	/// </summary>
	public List<object> List( string name )
	{
		for ( var i = 0; i < _tokens.Count; i++ )
		{
			if ( _tokens[i].Kind != Identifier || _identifiers[_tokens[i].Value] != name )
				continue;

			// name = [, or name : Array = [
			var next = i + 1;
			while ( next < _tokens.Count && next <= i + 3 && _tokens[next].Kind != Assign )
				next++;
			if ( next + 1 < _tokens.Count && _tokens[next].Kind == Assign && _tokens[next + 1].Kind == ListOpen )
			{
				next += 2;
				return ReadList( ref next );
			}
		}
		return null;
	}

	List<object> ReadList( ref int at )
	{
		var list = new List<object>();
		while ( at < _tokens.Count )
		{
			var (kind, value) = _tokens[at++];
			if ( kind == ListClose )
				break;
			if ( kind == ListOpen )
				list.Add( ReadList( ref at ) );
			else if ( kind == Constant && value < _constants.Count && _constants[value] is string text )
				list.Add( text );
		}
		return list;
	}

	/// <summary>A constant as encode_variant() stores it: strings are kept, the rest only stepped over.</summary>
	static object ReadConstant( byte[] data, ref int at )
	{
		var header = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( at ) );
		at += 4;
		var wide = (header & 1 << 16) != 0;
		switch ( header & 0xFFFF )
		{
			case 0: // null
				return null;
			case 1: // bool
				at += 4;
				return null;
			case 2 or 3: // int, float
				at += wide ? 8 : 4;
				return null;
			case 4: // String, padded to four bytes
				var length = BinaryPrimitives.ReadInt32LittleEndian( data.AsSpan( at ) );
				var text = Encoding.UTF8.GetString( data, at + 4, length );
				at += 4 + (length + 3) / 4 * 4;
				return text;
			case 5: // Vector2
				at += 8;
				return null;
			case 7: // Vector3
				at += 12;
				return null;
			case 6 or 9 or 10 or 14: // Rect2, Plane, Quat, Color
				at += 16;
				return null;
			default:
				throw new InvalidDataException( $"Compiled script constant of type {header & 0xFFFF}" );
		}
	}
}
