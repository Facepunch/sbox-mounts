using System;

namespace TheSims4.Dbpf;

/// <summary>DBPF resource address: type/group/instance, formatted "%08X:%08X:%016X".</summary>
public readonly record struct TgiKey( uint Type, uint Group, ulong Instance )
{
	public static readonly TgiKey Empty = default;

	public override string ToString() => $"{Type:X8}:{Group:X8}:{Instance:X16}";

	public static TgiKey Parse( string text )
	{
		var parts = text.Split( ':' );
		if ( parts.Length != 3 ) throw new FormatException( $"Invalid TGI key '{text}'" );
		return new TgiKey(
			uint.Parse( parts[0], System.Globalization.NumberStyles.HexNumber ),
			uint.Parse( parts[1], System.Globalization.NumberStyles.HexNumber ),
			ulong.Parse( parts[2], System.Globalization.NumberStyles.HexNumber ) );
	}
}
