using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace BlackOps2.Formats;

/// <summary>Something a map's script calls, with what it hands over: texts, numbers, places as three numbers, or null when that's only known while it runs.</summary>
public readonly record struct ScriptCall( string Within, string Name, object[] Args );

/// <summary>Something a map's script writes down, and where.</summary>
public readonly record struct ScriptNote( string Within, string Where, object Value );

/// <summary>
/// Reads the lists in a map's compiled script: which effect burns where, what makes which sound and how its props move.
/// Those are plain rows of calls. Nothing in it is ever run, so whatever a script decides for itself isn't known here.
/// </summary>
public sealed class ZoneScript
{
	const uint Magic = 0x43534780;
	/// <summary>All that a script can do, in the order of their numbers.</summary>
	const string Names = "End Return GetUndefined GetZero GetByte GetNegByte GetUShort GetNegUShort GetInteger GetFloat GetString GetIString GetVector GetLevelObject GetAnimObject GetSelf GetLevel GetGame GetAnim GetAnimation GetGameRef GetFunction CreateLocal SafeCreateLocals RemoveLocals EvalLocal EvalArray EvalLocalArrayRef EvalArrayRef ClearArray EmptyArray GetSelfObject EvalField EvalFieldRef ClearField SafeSetLocal SafeSetWaittillLocal ClearParams CheckClearParams EvalLocalRef SetVariableField CallBuiltin CallBuiltinMethod Wait WaitTillFrameEnd PreScriptCall Call CallPtr MCall MCallPtr TCall TCallPtr MTCall MTCallPtr DecTop CastFieldObject CastBool BoolNot BoolComplement JumpOnFalse JumpOnTrue JumpOnFalseExpr JumpOnTrueExpr Jump JumpBack Inc Dec | ^ & == != < > <= >= << >> + - * / % SizeOf WaitTillMatch WaitTill Notify EndOn VoidCodePos Switch EndSwitch Vector GetHash RealWait VectorConstant IsDefined VectorScale AnglesToUp AnglesToRight AnglesToForward AngleClamp180 VectorToAngles Abs GetTime GetDvar GetDvarInt GetDvarFloat GetDvarVector dcR dcG dcB dcA FirstArrayKey NextArrayKey ProfileStart ProfileStop SafeDecTop Nop Abort Object ThreadObject EvalLocalVar EvalLocalVarRef DevBegin DevEnd";

	const string Loader = "loadfx", Maker = "create";

	/// <summary>Something that a function calls by a name of its own.</summary>
	sealed record Local( string Name );

	/// <summary>Where the things handed over in a call begin.</summary>
	static readonly object Mark = new();

	public readonly List<ScriptCall> Calls = [];
	public readonly List<ScriptNote> Notes = [];

	readonly byte[] _data;
	readonly string[] _names = Names.Split( ' ' );
	readonly Dictionary<int, string> _texts = [], _functions = [], _clips = [];

	int U16( int at ) => BitConverter.ToUInt16( _data, at );
	int I32( int at ) => BitConverter.ToInt32( _data, at );
	float F32( int at ) => BitConverter.ToSingle( _data, at );
	static int Even( int at, int step ) => (at + step - 1) & ~(step - 1);

	string Text( int at )
	{
		if ( at <= 0 || at >= _data.Length ) return "";
		int end = Array.IndexOf( _data, (byte)0, at );
		return end < 0 ? "" : Encoding.Latin1.GetString( _data, at, end - at );
	}

	/// <summary>Null when it isn't a script.</summary>
	public static ZoneScript Read( byte[] data ) => data is { Length: > 64 } && BitConverter.ToUInt32( data, 0 ) == Magic ? new ZoneScript( data ) : null;

	ZoneScript( byte[] data )
	{
		_data = data;
		int clips = I32( 16 ), code = I32( 20 ), texts = I32( 24 ), exports = I32( 28 ), imports = I32( 32 ), size = I32( 44 );
		for ( int i = 0; i < U16( 50 ); i++ )
		{
			var (text, count) = (Text( U16( texts ) ), data[texts + 2]);
			texts += 4;
			for ( int k = 0; k < count; k++, texts += 4 ) _texts[I32( texts )] = text;
		}
		for ( int i = 0; i < U16( 54 ); i++ )
		{
			var (name, count) = (Text( U16( imports ) ), U16( imports + 4 ));
			imports += 8;
			for ( int k = 0; k < count; k++, imports += 4 ) _functions[I32( imports )] = name;
		}
		for ( int i = 0; clips > 0 && i < data[61]; i++ )
		{
			var (trees, count) = (U16( clips + 2 ), U16( clips + 4 ));
			clips += 8 + 4 * trees;
			for ( int k = 0; k < count; k++, clips += 8 ) _clips[I32( clips + 4 )] = Text( I32( clips ) );
		}

		var starts = Enumerable.Range( 0, U16( 52 ) ).Select( x => (At: I32( exports + x * 12 + 4 ), Name: Text( U16( exports + x * 12 + 8 ) )) ).OrderBy( x => x.At ).ToArray();
		for ( int i = 0; i < starts.Length; i++ )
			try
			{
				Follow( starts[i].Name, starts[i].At, i + 1 < starts.Length ? starts[i + 1].At : code + size );
			}
			// One that can't be followed to its end still said something until then
			catch ( Exception e ) when ( e is ArgumentException or IndexOutOfRangeException or InvalidOperationException ) { }
	}

	/// <summary>Go through a function from top to bottom, as if nothing in it ever jumped.</summary>
	void Follow( string within, int at, int end )
	{
		var stack = new Stack<object>();
		var locals = new List<string>();
		string place = "";
		int furthest = 0;
		object Pop() => stack.Count > 0 && stack.Peek() != Mark ? stack.Pop() : null;
		int Short() { at = Even( at, 2 ); at += 2; return U16( at - 2 ); }
		int Long() { at = Even( at, 4 ); at += 4; return I32( at - 4 ); }
		string Name() { at = Even( at, 2 ); at += 2; return _texts.TryGetValue( at - 2, out var text ) ? text : Text( U16( at - 2 ) ); }
		string NameOfLocal() => _data[at++] is var i && i < locals.Count ? locals[locals.Count - 1 - i] : "";
		object Number( float x ) => x;

		while ( at < end )
		{
			int start = at;
			var what = _names[_data[at++]];
			switch ( what )
			{
				case "End":
					stack.Clear();
					if ( furthest < at ) return;
					break;
				case "Return" or "Wait" or "RealWait" or "DecTop" or "SafeDecTop": Pop(); break;
				case "GetUndefined" or "GetGame" or "GetTime": stack.Push( null ); break;
				case "GetZero": stack.Push( Number( 0 ) ); break;
				case "GetByte": stack.Push( Number( _data[at++] ) ); break;
				case "GetNegByte": stack.Push( Number( -_data[at++] ) ); break;
				case "GetUShort": stack.Push( Number( Short() ) ); break;
				case "GetNegUShort": stack.Push( Number( -Short() ) ); break;
				case "GetInteger": stack.Push( Number( Long() ) ); break;
				case "GetFloat": Long(); stack.Push( F32( at - 4 ) ); break;
				case "GetString" or "GetIString": stack.Push( Name() ); break;
				case "GetVector":
					at = Even( at, 4 );
					stack.Push( new[] { F32( at ), F32( at + 4 ), F32( at + 8 ) } );
					at += 12;
					break;
				case "GetLevelObject": place = "level"; break;
				case "GetAnimObject": place = "anim"; break;
				case "GetSelfObject": place = "self"; break;
				case "GetGameRef": place = "game"; break;
				case "GetLevel": place = "level"; stack.Push( null ); break;
				case "GetAnim": place = "anim"; stack.Push( null ); break;
				case "GetSelf": place = "self"; stack.Push( null ); break;
				case "GetAnimation": Long(); stack.Push( _clips.GetValueOrDefault( at - 4 ) ); break;
				case "GetFunction": Long(); stack.Push( null ); break;
				case "CreateLocal": locals.Add( Name() ); break;
				case "SafeCreateLocals":
					for ( int n = _data[at++]; n > 0; n-- ) locals.Add( Name() );
					break;
				case "RemoveLocals": int gone = _data[at++]; locals.RemoveRange( locals.Count - gone, gone ); break;
				case "EvalLocal" or "EvalLocalVar": stack.Push( new Local( NameOfLocal() ) ); break;
				case "EvalLocalRef" or "EvalLocalVarRef": place = NameOfLocal(); break;
				case "EvalArray" or "NextArrayKey" or "GetDvarInt" or "GetDvarFloat" or "GetDvar": Pop(); if ( what is "EvalArray" or "NextArrayKey" ) Pop(); stack.Push( null ); break;
				case "EvalLocalArrayRef": place = $"{NameOfLocal()}[{Pop()}]"; break;
				case "EvalArrayRef": place = $"{place}[{Pop()}]"; break;
				case "ClearArray": Pop(); break;
				case "CastFieldObject": place = Pop() is Local thing ? thing.Name : ""; break;
				case "EmptyArray": stack.Push( null ); break;
				case "EvalField": Name(); stack.Push( null ); break;
				case "EvalFieldRef": place = $"{place}.{Name()}"; break;
				case "ClearField": Name(); break;
				case "SafeSetLocal": Notes.Add( new( within, NameOfLocal(), Pop() is var set and not Local ? set : null ) ); break;
				case "SafeSetWaittillLocal": at++; break;
				case "SetVariableField": Notes.Add( new( within, place, Pop() is var value and not Local ? value : null ) ); break;
				case "PreScriptCall" or "VoidCodePos": stack.Push( Mark ); break;
				case "CallBuiltin" or "CallBuiltinMethod" or "Call" or "MCall" or "TCall" or "MTCall" or "CallPtr" or "MCallPtr" or "TCallPtr" or "MTCallPtr":
					{
						at++;
						string name = null;
						if ( what.EndsWith( "Ptr" ) ) Pop();
						else
						{
							at = Even( at, 4 );
							name = _functions.GetValueOrDefault( at ) ?? _functions.GetValueOrDefault( start );
							at += 4;
						}
						if ( what[0] == 'M' || what.EndsWith( "Method" ) ) Pop();
						var args = new List<object>();
						while ( stack.Count > 0 && stack.Peek() != Mark ) args.Add( stack.Pop() is var x and not Local ? x : null );
						if ( stack.Count > 0 ) stack.Pop();
						if ( name is not null ) Calls.Add( new( within, name, args.ToArray() ) );
						// What it loads goes by its path, and what it makes by its first name
						stack.Push( args.Count > 0 && (name == Loader || name?.StartsWith( Maker ) == true) ? args[0] : null );
						break;
					}
				case "JumpOnFalse" or "JumpOnTrue" or "JumpOnFalseExpr" or "JumpOnTrueExpr" or "Jump" or "JumpBack":
					{
						int way = Short();
						if ( what != "JumpBack" ) furthest = Math.Max( furthest, at + (short)way );
						if ( what is not ("Jump" or "JumpBack") ) Pop();
						break;
					}
				case "SizeOf" or "IsDefined" or "AnglesToUp" or "AnglesToRight" or "AnglesToForward" or "AngleClamp180" or "VectorToAngles" or "Abs" or "GetDvarVector" or "FirstArrayKey" or "BoolNot" or "BoolComplement":
					Pop();
					stack.Push( null );
					break;
				case "|" or "^" or "&" or "==" or "!=" or "<" or ">" or "<=" or ">=" or "<<" or ">>" or "+" or "-" or "*" or "/" or "%":
					Pop();
					Pop();
					stack.Push( null );
					break;
				case "WaitTillMatch": at++; Pop(); Pop(); Pop(); break;
				case "WaitTill" or "EndOn": Pop(); Pop(); break;
				case "Notify":
					Pop();
					while ( stack.Count > 0 && stack.Peek() != Mark ) stack.Pop();
					if ( stack.Count > 0 ) stack.Pop();
					break;
				case "Switch": Long(); Pop(); break;
				case "EndSwitch": int cases = Long(); at = Even( at, 4 ) + cases * 8; break;
				case "Vector":
					{
						var (x, y, z) = (Pop(), Pop(), Pop());
						stack.Push( x is float a && y is float b && z is float c ? new[] { a, b, c } : null );
						break;
					}
				case "GetHash": Long(); stack.Push( null ); break;
				case "VectorConstant":
					{
						int bits = _data[at++];
						float Side( int more, int less ) => (bits & more) != 0 ? 1 : (bits & less) != 0 ? -1 : 0;
						stack.Push( new[] { Side( 32, 16 ), Side( 8, 4 ), Side( 2, 1 ) } );
						break;
					}
				case "VectorScale":
					{
						var (way, by) = (Pop(), Pop());
						stack.Push( way is float[] v && by is float times ? new[] { v[0] * times, v[1] * times, v[2] * times } : null );
						break;
					}
				case "DevBegin": at += Short(); break;
			}
		}
	}
}
