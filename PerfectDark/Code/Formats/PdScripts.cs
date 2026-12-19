using System;
using System.Collections.Generic;
using System.IO;

namespace PerfectDark.Formats;

/// <summary>One script: its id and where its commands start.</summary>
public sealed class PdScript
{
	public int Id;
	public byte[] Bytes;
	public int Start;

	/// <summary>Ids from 0x1000 up belong to no character: the level runs them itself from the start.</summary>
	public bool StartsItself => Id >= 0x1000;
}

/// <summary>One command of a script, with its arguments read.</summary>
public struct PdCommand
{
	/// <summary>Bytes from the start of the script, and to the command after.</summary>
	public int Offset, Length;
	public int Number;
	public int[] Args;
}

/// <summary>
/// Reads level scripts. A script is a run of commands: a two-byte number, then arguments, ending
/// with command 4. A level's setup file lists its scripts as rows of address and id (header word
/// 0x18); the scripts every level shares are listed the same way in the game's data segment, by
/// memory address.
///
/// How long each command is comes from a table in the data segment, one two-byte length for each
/// command number. With it any script can be walked without knowing what its commands mean. One
/// command, a note to a developer's console, has no fixed length: it runs to a zero byte.
///
/// Format reference: struct ailist, g_CommandLengths and chraiGetCommandLength in
/// src/game/chrai.c, fgsfdsfgs/perfect_dark.
/// </summary>
public static class PdScripts
{
	public const int Jump = 0x0000, JumpFromStart = 0x0001, Label = 0x0002, Yield = 0x0003, End = 0x0004, Print = 0x00B5;
	const int MostCommands = 600, LongestCommand = 64, MostScripts = 4096, MostSteps = 100000;

	public static ushort[] ReadLengths( byte[] data )
	{
		var lengths = new List<ushort>();
		for ( int at = PdRomLayout.ScriptLengthsOffset; at + 2 <= data.Length && lengths.Count < MostCommands; at += 2 )
		{
			int length = Be.U16( data, at );
			if ( length > LongestCommand ) break;
			lengths.Add( (ushort)length );
		}
		return lengths.ToArray();
	}

	/// <summary>The scripts in a level's setup file.</summary>
	public static List<PdScript> ReadLevel( byte[] setup, ushort[] lengths )
	{
		var scripts = new List<PdScript>();
		if ( setup is null || setup.Length < 0x20 ) return scripts;

		long table = Be.U32( setup, 0x18 );
		for ( int i = 0; table != 0 && i < MostScripts; i++ )
		{
			long row = table + i * 8L;
			if ( row + 8 > setup.Length ) throw new InvalidDataException( "script list runs off the setup file" );
			long start = Be.U32( setup, (int)row );
			if ( start == 0 ) break;
			if ( start >= setup.Length ) throw new InvalidDataException( "script starts outside the setup file" );
			scripts.Add( new PdScript { Id = Be.S32( setup, (int)row + 4 ), Bytes = setup, Start = (int)start } );
		}
		return scripts;
	}

	/// <summary>The scripts every level shares, from the game's data segment.</summary>
	public static List<PdScript> ReadShared( byte[] data, ushort[] lengths )
	{
		var scripts = new List<PdScript>();
		for ( int row = PdRomLayout.SharedScriptsOffset, i = 0; row + 8 <= data.Length && i < MostScripts; row += 8, i++ )
		{
			long start = (long)Be.U32( data, row ) - PdRomLayout.DataAddress;
			if ( start <= 0 || start >= data.Length ) break;
			scripts.Add( new PdScript { Id = Be.S32( data, row + 4 ), Bytes = data, Start = (int)start } );
		}
		return scripts;
	}

	/// <summary>How long the command at this place is, or -1 if it is not a command.</summary>
	public static int LengthAt( byte[] bytes, int at, ushort[] lengths )
	{
		if ( at < 0 || at + 2 > bytes.Length ) return -1;
		int number = Be.U16( bytes, at );
		if ( number == Print )
		{
			int end = at + 2;
			while ( end < bytes.Length && bytes[end] != 0 ) end++;
			return end < bytes.Length ? end - at + 1 : -1;
		}
		if ( number >= lengths.Length || lengths[number] < 2 || at + lengths[number] > bytes.Length ) return -1;
		return lengths[number];
	}

	/// <summary>Reads the command at an offset into a script.</summary>
	public static PdCommand ReadAt( PdScript script, int offset, ushort[] lengths )
	{
		int at = script.Start + offset;
		int length = LengthAt( script.Bytes, at, lengths );
		if ( length < 0 ) throw new InvalidDataException( $"script {script.Id:x4} has no command at {offset}" );

		var command = new PdCommand { Offset = offset, Length = length, Number = Be.U16( script.Bytes, at ), Args = Array.Empty<int>() };
		if ( command.Number == Print ) return command;

		// Arguments are read by the catalogue's layout when it agrees with the cartridge's length, else as plain bytes.
		string layout = PdScriptCatalog.TryGet( command.Number, out var shape ) && PdScriptCatalog.Length( shape ) == length ? shape.Arguments : new string( 'b', length - 2 );
		command.Args = new int[layout.Length];
		int p = at + 2;
		for ( int i = 0; i < layout.Length; i++ )
		{
			int size = PdScriptCatalog.Size( layout[i] );
			command.Args[i] = size switch { 2 => Be.U16( script.Bytes, p ), 4 => Be.S32( script.Bytes, p ), _ => script.Bytes[p] };
			p += size;
		}
		return command;
	}

	/// <summary>Every command of a script in order, to its end.</summary>
	public static IEnumerable<PdCommand> Walk( PdScript script, ushort[] lengths )
	{
		int offset = 0;
		for ( int step = 0; step < MostSteps; step++ )
		{
			var command = ReadAt( script, offset, lengths );
			yield return command;
			if ( command.Number == End ) yield break;
			offset += command.Length;
		}
		throw new InvalidDataException( $"script {script.Id:x4} does not end" );
	}

	/// <summary>
	/// Where a label is, searching forward from an offset: the game's own rule, under which the same
	/// label number may be used more than once in a script. -1 if the script ends first.
	/// </summary>
	public static int FindLabel( PdScript script, int from, int label, ushort[] lengths )
	{
		int offset = from;
		for ( int step = 0; step < MostSteps; step++ )
		{
			int at = script.Start + offset;
			int length = LengthAt( script.Bytes, at, lengths );
			if ( length < 0 ) return -1;
			int number = Be.U16( script.Bytes, at );
			if ( number == Label && script.Bytes[at + 2] == label ) return offset;
			if ( number == End ) return -1;
			offset += length;
		}
		return -1;
	}
}
