namespace FromSoftware;

/// <summary>
/// 128 groups. Every patch of ground lists the groups that are seen from it, and everything that is drawn the groups it is
/// in. That is how maps have rough versions of what is far away, and nothing where someone can only see it by mistake.
/// </summary>
public record struct DrawGroups( ulong Low, ulong High )
{
	/// <summary>For what is seen from everywhere.</summary>
	public static DrawGroups All => new( ~0ul, ~0ul );

	public readonly bool IsEmpty => Low == 0 && High == 0;
	public readonly bool Shares( DrawGroups other ) => (Low & other.Low) != 0 || (High & other.High) != 0;
	public static DrawGroups operator |( DrawGroups a, DrawGroups b ) => new( a.Low | b.Low, a.High | b.High );

	internal static DrawGroups Read( ArchiveData data, long at ) =>
		new( data.UInt32( at ) | (ulong)data.UInt32( at + 4 ) << 32, data.UInt32( at + 8 ) | (ulong)data.UInt32( at + 12 ) << 32 );

	/// <summary>As text, as numbers this long do not survive being saved with a map.</summary>
	public override readonly string ToString() => $"{Low:x} {High:x}";

	public static DrawGroups Parse( string text )
	{
		var parts = (text ?? "").Split( ' ' );
		return parts.Length == 2 && ulong.TryParse( parts[0], System.Globalization.NumberStyles.HexNumber, null, out var low ) && ulong.TryParse( parts[1], System.Globalization.NumberStyles.HexNumber, null, out var high ) ? new( low, high ) : default;
	}
}
