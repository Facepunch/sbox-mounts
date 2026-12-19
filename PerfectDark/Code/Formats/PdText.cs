using System;
using System.Collections.Generic;
using System.Text;

namespace PerfectDark.Formats;

/// <summary>
/// The game's words: messages, objectives, names. They are in language files, one per bank; a
/// file is a table of where each string starts, then the strings, each ending in a zero byte. A
/// piece of text is named by one number: the bank times 512, plus its place in the bank. Which
/// file holds which bank is a list of file numbers in the game's data segment.
///
/// Format reference: src/game/lang.c, fgsfdsfgs/perfect_dark.
/// </summary>
public static class PdText
{
	const int MostStrings = 4096;

	public static (int Bank, int Index) Split( int text ) => (text >> 9, text & 0x1FF);

	/// <summary>The file holding a bank's English text, or 0 if there is no such bank.</summary>
	public static int FileOfBank( byte[] data, int bank )
	{
		int at = PdRomLayout.TextBanksOffset + bank * 2;
		return bank > 0 && bank < 128 && at + 2 <= data.Length ? Be.U16( data, at ) : 0;
	}

	public static List<string> Read( byte[] file )
	{
		var strings = new List<string>();
		if ( file is null || file.Length < 4 ) return strings;

		// The table runs up to where the earliest string begins. An entry of zero is a string that is not there.
		long tableEnd = file.Length;
		for ( int i = 0; i < MostStrings && i * 4 + 4 <= tableEnd; i++ )
		{
			long offset = Be.U32( file, i * 4 );
			if ( offset != 0 && offset < tableEnd ) tableEnd = offset;
		}

		int count = (int)Math.Min( tableEnd / 4, MostStrings );
		for ( int i = 0; i < count && i * 4 + 4 <= file.Length; i++ )
		{
			long start = Be.U32( file, i * 4 );
			if ( start == 0 || start >= file.Length ) { strings.Add( "" ); continue; }

			int end = (int)start;
			while ( end < file.Length && file[end] != 0 ) end++;
			strings.Add( Encoding.Latin1.GetString( file, (int)start, end - (int)start ).TrimEnd( '\n' ) );
		}
		return strings;
	}
}
