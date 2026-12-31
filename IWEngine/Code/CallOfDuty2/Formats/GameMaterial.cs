using System;
using System.IO;
using System.Text;

namespace IWEngine.CallOfDuty2.Formats;

/// <summary>How something covers what's behind it.</summary>
public enum Blending { None, Cut, Blend, Add, Darken }

/// <summary>What one of the game's surfaces looks like.</summary>
/// <param name="Picture">Its picture, or null when it can't be seen.</param>
/// <param name="Lifted">It lies on something else.</param>
/// <param name="Glows">It's as bright in the dark.</param>
/// <param name="Ground">What it's made of, as the game numbers it.</param>
/// <param name="Columns">How many pictures next to each other its picture is made of, for things that change.</param>
public sealed record SurfaceLook( string Name, string Picture, Blending Blending, bool TwoSided = false, bool Lifted = false, bool Glows = false, bool Sky = false, bool Water = false, int Ground = 0, int Columns = 1, int Rows = 1 )
{
	/// <summary>Its bumps, or null when it has none.</summary>
	public string Bumps { get; init; }
	/// <summary>Where it's shiny, or null when it isn't.</summary>
	public string Shine { get; init; }
	/// <summary>A finer picture that is mixed in, and how often it repeats for each time that the other one does.</summary>
	public string Detail { get; init; }
	public (float U, float V) DetailScale { get; init; } = (1, 1);
	/// <summary>Its corners say how much of it is left.</summary>
	public bool Fades => Blending is Blending.Blend or Blending.Add or Blending.Darken;

	/// <summary>Read one of the game's materials.</summary>
	public static SurfaceLook Read( string name, byte[] file )
	{
		if ( file.Length < 0x44 ) throw new InvalidDataException( "The file ends too early" );
		uint number( int at ) => at + 4 <= file.Length ? BitConverter.ToUInt32( file, at ) : 0;
		string text( int at ) => file.AsSpan( (int)number( at ) is var from && from < file.Length ? from : file.Length ) is var rest && rest.IndexOf( (byte)0 ) is > 0 and var end ? Encoding.Latin1.GetString( rest[..end] ) : "";
		uint state = number( 0x2C );
		uint from = state & 15, to = state >> 4 & 15, mixes = state >> 8 & 7;
		var kind = text( 0x38 );
		// How what's drawn and what's there already are put together
		var blending = mixes != 0 && (from, to) is not (2, 1 ) ? to switch { 2 => Blending.Add, 3 => Blending.Darken, _ => Blending.Blend } : (state & 0x800) == 0 ? Blending.Cut : Blending.None;

		string picture = null, bumps = null, shine = null, detail = null;
		int pictures = BitConverter.ToUInt16( file, 0x34 ), settings = BitConverter.ToUInt16( file, 0x36 ), at = (int)number( 0x3C );
		for ( int i = 0; i < pictures; i++, at += 12 )
			switch ( text( at ) )
			{
				case "colorMap": picture = text( at + 8 ); break;
				case "normalMap" when text( at + 8 ) is ['~', ..] or [not ('$' or '@'), ..]: bumps = text( at + 8 ); break;
				case "specularMap" when !text( at + 8 ).StartsWith( '$' ): shine = text( at + 8 ); break;
				case "detailMap" when !text( at + 8 ).StartsWith( '$' ): detail = text( at + 8 ); break;
			}
		var scale = (8f, 8f);
		at = (int)number( 0x40 );
		for ( int i = 0; i < settings; i++, at += 20 )
			if ( text( at ) == "detailScale" ) scale = (BitConverter.ToSingle( file, at + 4 ), BitConverter.ToSingle( file, at + 8 ));
		return new( name, picture, blending, (state >> 14 & 3) == 1, (number( 0x30 ) & 0x30) != 0, kind.StartsWith( "unlit" ), kind == "sky", kind == "water", (int)(number( 0x24 ) >> 20 & 31), Math.Max( 1, (int)file[14] ), Math.Max( 1, (int)file[15] ) )
		{
			Bumps = bumps,
			Shine = shine,
			Detail = detail,
			DetailScale = scale
		};
	}
}
