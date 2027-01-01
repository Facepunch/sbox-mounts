using System;
using System.Collections.Generic;
using System.Globalization;

namespace BlakeStone;

// One gate per recipient on the host, independent of the selected weapon.
internal struct MessageGate
{
	internal const int General = 0x200, Bonus = 0x3000, PowerUp = 0x7000, SystemMessage = 0x7fff;
	internal const double Standard = 300d / 70;
	int priority;
	double expires;

	internal bool Accept( string text, int incoming, double duration, double now )
	{
		if ( string.IsNullOrEmpty( text ) ) return false;
		if ( expires != 0 && now >= expires ) priority = 0;
		if ( incoming < priority ) return false;
		priority = incoming == SystemMessage ? 0 : incoming;
		expires = duration > 0 ? now + duration : 0;
		return true;
	}
}

// Local to one map instance. Client duration starts on receipt.
internal sealed class InfoArea
{
	internal readonly record struct Run( string Text, int X, int Y, int Color );
	internal readonly List<Run> Runs = [];
	internal int Background { get; private set; }
	double received, expires;

	internal void Draw( InfoFont font, VSwap pictures, byte[] pixels, byte alpha = 128 )
	{
		for ( int i = 0; i < pixels.Length; i += 4 )
		{
			pictures.WriteColor( Background, pixels.AsSpan( i ) );
			pixels[i + 3] = alpha;
		}
		foreach ( var run in Runs )
		{
			Pass( run, 1, 4 );
			Pass( run, 0, run.Color );
		}
		void Pass( Run run, int offset, int color )
		{
			int x = run.X - 3 + offset, y = run.Y - 155 + offset;
			foreach ( var ch in run.Text )
			{
				var glyph = font.Glyph( ch );
				int width = font.Width( ch );
				for ( int i = 0; i < glyph.Length; i++ )
				{
					int px = x + i % width, py = y + i / width;
					if ( glyph[i] != 0 && (uint)px < 109 && (uint)py < 37 )
						pictures.WriteColor( color, pixels.AsSpan( 4 * (py * 109 + px) ) );
				}
				x += width;
			}
		}
	}

	internal bool Visible( double now, double newerThan = 0 )
	{
		if ( newerThan > received || (expires != 0 && now >= expires) ) Runs.Clear();
		return Runs.Count != 0;
	}

	internal void Receive( string text, float duration, double now, InfoFont font, int wrapWidth = 108 )
	{
		received = now;
		expires = duration > 0 ? now + duration : 0;
		Runs.Clear();
		Background = 1;
		int x = 3, y = 155, margin = 3, color = 0xa6, edge = 3 + wrapWidth;
		void Line() { x = margin; y += 6; }
		int Measure( ReadOnlySpan<char> value )
		{
			int width = 0;
			foreach ( var ch in value ) width += font.Width( ch );
			return width;
		}
		void Append( ReadOnlySpan<char> part )
		{
			if ( part.IsEmpty ) return;
			if ( wrapWidth > 0 && Runs.Count > 0 && Runs[^1] is var prev &&
				prev.Y == y && prev.Color == color && prev.X + Measure( prev.Text ) == x )
				Runs[^1] = prev with { Text = string.Concat( prev.Text.AsSpan(), part ) };
			else Runs.Add( new Run( part.ToString(), x, y, color ) );
			x += Measure( part );
		}
		void Wrap( ReadOnlySpan<char> part )
		{
			for ( int i = 0; i < part.Length; )
			{
				int start = i;
				while ( i < part.Length && char.IsWhiteSpace( part[i] ) ) i++;
				var spaces = part[start..i];
				int first = i;
				while ( i < part.Length && !char.IsWhiteSpace( part[i] ) ) i++;
				var word = part[first..i];
				if ( !word.IsEmpty && x + Measure( part[start..i] ) > edge && x > margin )
				{
					Line();
					spaces = default;
				}
				if ( x + Measure( spaces ) <= edge ) Append( spaces );
				if ( x + Measure( word ) <= edge ) Append( word );
				else for ( int j = 0; j < word.Length; j++ )
				{
					if ( x + font.Width( word[j] ) > edge && x > margin ) Line();
					Append( word.Slice( j, 1 ) );
				}
			}
		}

		for ( int i = 0; i < text.Length; )
		{
			char ch = text[i++];
			if ( ch is '\r' or '\n' ) { Line(); continue; }
			if ( ch != '^' )
			{
				int start = i - 1;
				while ( i < text.Length && text[i] is not ('^' or '\r' or '\n') ) i++;
				if ( wrapWidth > 0 ) Wrap( text.AsSpan( start, i - start ) );
				else Append( text.AsSpan( start, i - start ) );
				continue;
			}
			if ( i + 2 > text.Length ) break;
			string command = text.Substring( i, 2 ).ToUpperInvariant();
			i += 2;
			if ( command == "XX" ) break;
			if ( command == "DM" ) margin = 3;
			if ( command is not ("FC" or "BG" or "LM") ) continue;
			int count = Math.Min( command == "LM" ? 3 : 2, text.Length - i );
			var digits = text.AsSpan( i, count );
			i += count;
			if ( !int.TryParse( digits, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int value ) ) continue;
			if ( command == "FC" ) color = value;
			else if ( command == "BG" ) Background = value;
			else margin = value == 0xfff ? x : value;
		}
	}
}
