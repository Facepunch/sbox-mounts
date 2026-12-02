namespace Source1.Valve;

internal class LaterMapFormat( bool versionFirst = false ) : BspFormat
{
	internal override bool VersionFirstLumps => versionFirst;
	internal override PropLayout StaticProps( int version ) => version switch
	{
		7 or 8 => new( 68, TintOffset: 64 ),
		9 => new( 72, TintOffset: 64 ),
		10 => new( 76, TintOffset: 64 ),
		_ => base.StaticProps( version )
	};
}

internal sealed class DotaMapFormat : LaterMapFormat
{
	internal override int MaxVersion => 23;
}

internal sealed class CsgoMapFormat : LaterMapFormat
{
	internal override PropLayout StaticProps( int version ) => version == 11
		? new( 80, TintOffset: 64, ScaleOffset: 76 ) : base.StaticProps( version );
}
