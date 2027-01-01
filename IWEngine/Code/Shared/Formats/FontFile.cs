using System.Collections.Generic;

namespace IWEngine.Formats;

/// <param name="Top">How far above the line it begins, as a negative number.</param>
/// <param name="U0">Where it is in the picture of all letters.</param>
public sealed record FontGlyph( float Left, float Top, float Advance, int Width, int Height, float U0, float V0, float U1, float V1, string Picture = null );

/// <summary>One of a game's typefaces.</summary>
/// <param name="Picture">The name of what all of its letters are painted with.</param>
public sealed record FontFile( string Name, float Height, string Picture, Dictionary<char, FontGlyph> Letters );
