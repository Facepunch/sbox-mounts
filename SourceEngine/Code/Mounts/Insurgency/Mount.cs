using System;

namespace Source1.Insurgency;

public sealed partial class Mount : SourceGameMount
{
	protected override string ContentDirectory => "insurgency";
	public override string Ident => "insurgency";
	public override string Title => "Insurgency";
	public override long AppId => 222880;
	internal override BspFormat CreateMapFormat() => new Valve.LaterMapFormat();

	internal override void PrepareMap( string path, BspFile bsp )
	{
		// Insurgency stores the bevel and thin flags as separate bytes.
		foreach ( ref var side in bsp.collisionBrushSides.AsSpan() )
			side.Bevel &= 0xff;

		AdjustTerrainLighting( path, bsp );
		ResolveSoundscapeProxies( bsp.Entities );
	}
}
