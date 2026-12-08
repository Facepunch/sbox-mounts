using System;

namespace Source1;

internal static class SourceNumber
{
	internal static int PrefixLength( ReadOnlySpan<char> text )
	{
		var length = !text.IsEmpty && text[0] is '+' or '-' ? 1 : 0;
		var digits = 0;
		while ( length < text.Length && char.IsAsciiDigit( text[length] ) ) { length++; digits++; }
		if ( length < text.Length && text[length] == '.' )
		{
			length++;
			while ( length < text.Length && char.IsAsciiDigit( text[length] ) ) { length++; digits++; }
		}
		if ( digits == 0 )
			return 0;
		if ( length < text.Length && text[length] is 'e' or 'E' )
		{
			var exponent = length++;
			if ( length < text.Length && text[length] is '+' or '-' ) length++;
			var start = length;
			while ( length < text.Length && char.IsAsciiDigit( text[length] ) ) length++;
			if ( length == start ) length = exponent;
		}
		return length;
	}
}
